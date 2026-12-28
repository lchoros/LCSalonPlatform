using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NodaTime;
using Salon.Core.Appointments;
using Salon.Core.Domain;
using Salon.Core.Payments;
using Salon.Core.Settings;
using Salon.Data;
using Salon.Services.Appointments;
using Salon.Services.Settings;

namespace Salon.Services.Payments;

/// <summary>ADR 0173. Every read goes through the tenant filter; every write holds the visit's lock first (ADR 0156, ADR 0165).</summary>
internal sealed class MoneyBackService(SalonDbContext db, ISettingService settings, IClock clock, ILogger<MoneyBackService> logger) : IMoneyBackService
{
    /// <summary>More cancelled visits than this are not listed for one client.</summary>
    private const int MaxForClient = 20;

    private static readonly ClientAccountEntryKind[] Paid = [.. MoneyBackRules.PaidKinds];
    private static readonly ClientAccountEntryKind[] Returned = [.. MoneyBackRules.GivenBackKinds];
    private static readonly ClientAccountEntryKind[] Counted = [.. Paid, .. Returned];

    public async Task<VisitMoney> GetForVisitAsync(Guid appointmentId, CancellationToken cancellationToken = default)
    {
        var parts = await PartsAsync(appointmentId, cancellationToken).ConfigureAwait(false);
        var active = AppointmentStateMachine.Active.ToArray();
        var standing = await db.Appointments.AsNoTracking()
            .Where(a => parts.Contains(a.Id) && active.Contains(a.Status))
            .Join(db.ClientAccountEntries, a => a.Id, e => e.AppointmentId, (a, e) => new { e.Kind, e.Amount, e.Currency, e.Method })
            .Where(e => Counted.Contains(e.Kind))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var held = standing.Sum(e => Paid.Contains(e.Kind) ? e.Amount : -e.Amount);
        return new VisitMoney(
            held > 0m ? new Money(held, standing[0].Currency) : null,
            standing.All(e => e.Kind is ClientAccountEntryKind.DepositPaid or ClientAccountEntryKind.DepositReturned),
            [.. (await ReadAsync(db.Appointments.Where(a => parts.Contains(a.Id)), cancellationToken).ConfigureAwait(false)).OrderBy(v => v.Start)])
        {
            ByVoucher = standing.Any(e => Paid.Contains(e.Kind) && e.Method == PaymentMethod.Voucher),
        };
    }

    public async Task<IReadOnlyList<CancelledVisitMoney>> ListForClientsAsync(IReadOnlyCollection<Guid> clientIds, Instant from, CancellationToken cancellationToken = default)
        => [.. (await ReadAsync(db.Appointments.Where(a => clientIds.Contains(a.ClientId) && a.Start >= from), cancellationToken).ConfigureAwait(false))
            .OrderByDescending(v => v.Start).ThenByDescending(v => v.AppointmentId)
            .Take(MaxForClient)];

    public Task<bool> AskAsync(Guid appointmentId, string? reason, CancellationToken cancellationToken = default)
        => VisitLock.InTransactionAsync(db, () => AskLockedAsync(appointmentId, reason, cancellationToken), cancellationToken);

    private async Task<bool> AskLockedAsync(Guid appointmentId, string? reason, CancellationToken cancellationToken)
    {
        // The same form twice, or the money going back at this very moment: one after the other, in the order of the ids.
        foreach (var id in await PartsAsync(appointmentId, cancellationToken).ConfigureAwait(false))
        {
            await VisitLock.HoldAsync(db, id, cancellationToken).ConfigureAwait(false);
        }

        var open = (await GetForVisitAsync(appointmentId, cancellationToken).ConfigureAwait(false)).Cancelled.Where(c => c.State == MoneyBackState.SalonDecides).ToArray();
        foreach (var visit in open)
        {
            db.MoneyBackRequests.Add(new MoneyBackRequest { AppointmentId = visit.AppointmentId, AskedAt = clock.GetCurrentInstant(), Reason = Shorten(reason) });
            logger.LogInformation("The client asked for the money of appointment {AppointmentId} back", visit.AppointmentId);
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return open.Length > 0;
    }

    /// <summary>The appointments of the visit this one belongs to, in the order of their ids: the order everybody locks them in.</summary>
    private Task<List<Guid>> PartsAsync(Guid appointmentId, CancellationToken cancellationToken)
        => db.Appointments.AsNoTracking()
            .Where(a => a.Id == appointmentId || (a.VisitGroupId != null && db.Appointments.Any(b => b.Id == appointmentId && b.VisitGroupId == a.VisitGroupId)))
            .OrderBy(a => a.Id)
            .Select(a => a.Id)
            .ToListAsync(cancellationToken);

    /// <summary>The cancelled ones among <paramref name="visits"/> that money was paid for, each with what became of it.</summary>
    private async Task<List<CancelledVisitMoney>> ReadAsync(IQueryable<Appointment> visits, CancellationToken cancellationToken)
    {
        var rows = await visits.AsNoTracking()
            .Where(a => (a.Status == AppointmentStatus.CancelledByClient || a.Status == AppointmentStatus.CancelledBySalon)
                && db.ClientAccountEntries.Any(e => e.AppointmentId == a.Id && Paid.Contains(e.Kind)))
            .Select(a => new
            {
                a.Id,
                a.ClientId,
                a.ServiceId,
                Service = db.Services.Where(s => s.Id == a.ServiceId).Select(s => s.Name).FirstOrDefault(),
                a.Start,
                a.Status,
                a.CancelledAt,
                a.CancelledLate,
                a.Currency,
                a.PublicToken,
                Request = db.MoneyBackRequests.FirstOrDefault(r => r.AppointmentId == a.Id),
            })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        if (rows.Count == 0)
        {
            return [];
        }

        var ids = rows.Select(r => r.Id).ToArray();
        var lines = (await db.ClientAccountEntries.AsNoTracking()
            .Where(e => e.AppointmentId != null && ids.Contains(e.AppointmentId.Value) && Counted.Contains(e.Kind))
            .Select(e => new { e.AppointmentId, e.Kind, e.Amount, e.At, e.Method })
            .ToListAsync(cancellationToken).ConfigureAwait(false)).ToLookup(e => e.AppointmentId!.Value);
        var policy = await settings.LoadAsync<CancellationPolicySettings>(cancellationToken).ConfigureAwait(false);
        var found = new List<CancelledVisitMoney>(rows.Count);
        foreach (var row in rows)
        {
            var back = lines[row.Id].Where(e => Returned.Contains(e.Kind)).ToArray();
            var givenBack = back.Sum(e => e.Amount);
            var held = lines[row.Id].Where(e => Paid.Contains(e.Kind)).Sum(e => e.Amount) - givenBack;
            var late = CancellationPolicy.WasLate(row.CancelledLate, row.Start, row.CancelledAt, policy);
            found.Add(new CancelledVisitMoney(
                row.Id,
                row.ClientId,
                row.ServiceId,
                row.Service ?? string.Empty,
                row.Start,
                row.Status,
                row.CancelledAt,
                MoneyBackRules.State(row.Status, late, held, givenBack, row.Request is not null, row.Request?.KeptAt is not null),
                new Money(held, row.Currency),
                new Money(givenBack, row.Currency),
                back.Length > 0 ? back.Max(e => e.At) : null)
            {
                PublicToken = row.PublicToken,
                ByVoucher = lines[row.Id].Any(e => Paid.Contains(e.Kind) && e.Method == PaymentMethod.Voucher),
                AskedAt = row.Request?.AskedAt,
                Reason = row.Request?.Reason,
                SalonNote = row.Request?.KeptNote,
            });
        }

        return found;
    }

    /// <summary>Trimmed and cut to what is kept; null for nothing. Too many words must not stop a cancellation.</summary>
    private static string? Shorten(string? text)
    {
        var trimmed = text?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed.Length <= MoneyBackRequest.TextMaxLength ? trimmed : trimmed[..MoneyBackRequest.TextMaxLength];
    }
}