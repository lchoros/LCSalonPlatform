using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NodaTime;
using Salon.Core.Appointments;
using Salon.Core.Domain;
using Salon.Core.Payments;
using Salon.Core.Settings;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Services.Availability;
using Salon.Services.Localization;
using Salon.Services.Payments;
using Salon.Services.Settings;
using Salon.Services.Tenancy;

namespace Salon.Services.Appointments;

/// <summary>
/// Reads through the tenant filter, for many visits at once: the day list asks about a whole day. The status goes back
/// through <see cref="IBookingService"/> and the money through <see cref="IClientAccountService"/>, in one transaction
/// (ADR 0161).
/// </summary>
internal sealed class NoShowService(
    SalonDbContext db,
    IBookingService booking,
    IClientAccountService accounts,
    ISettingService settings,
    ILocalizationService localizer,
    ITenantContext tenantContext,
    ITenantLookup tenantLookup,
    IClock clock,
    ILogger<NoShowService> logger) : INoShowService
{
    public async Task<IReadOnlyDictionary<Guid, NoShowPreview>> PreviewAsync(IReadOnlyCollection<Guid> appointmentIds, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(appointmentIds);
        if (appointmentIds.Count == 0)
        {
            return new Dictionary<Guid, NoShowPreview>();
        }

        var policy = await settings.LoadAsync<CancellationPolicySettings>(cancellationToken).ConfigureAwait(false);
        var visits = await db.Appointments.AsNoTracking()
            .Where(a => appointmentIds.Contains(a.Id))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var deposits = await LinesAsync(appointmentIds, [ClientAccountEntryKind.DepositPaid, ClientAccountEntryKind.DepositReturned], cancellationToken).ConfigureAwait(false);
        var now = clock.GetCurrentInstant();
        return visits.ToDictionary(v => v.Id, v =>
        {
            var own = deposits[v.Id].ToList();
            var held = own.FirstOrDefault(d => d.Kind == ClientAccountEntryKind.DepositPaid && !own.Any(r => r.RelatedEntryId == d.Id))?.Money;
            // The same sum as the fee page's (ADR 0023): a deposit held counts toward the fee.
            var fee = CancellationPolicy.Propose(AppointmentStatus.NoShow, v.Start, null, v.Price, policy)?.Amount;
            var left = (fee?.Amount ?? 0m) - (held?.Amount ?? 0m);
            return new NoShowPreview(left > 0m ? v.Price with { Amount = left } : null, held, v.End > now);
        });
    }

    public async Task<NoShowUndo?> FindUndoAsync(Guid appointmentId, CancellationToken cancellationToken = default)
    {
        var visits = await db.Appointments.AsNoTracking()
            .Where(a => a.Id == appointmentId && a.Status == AppointmentStatus.NoShow)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return (await UndosAsync(visits, cancellationToken).ConfigureAwait(false)).SingleOrDefault();
    }

    public async Task<IReadOnlyList<MarkedNoShow>> MarkedTodayAsync(LocalDate day, CancellationToken cancellationToken = default)
    {
        var zone = await TenantZone.ResolveAsync(tenantContext, tenantLookup, cancellationToken).ConfigureAwait(false);
        var dayStart = zone.AtStartOfDay(day).ToInstant();
        var dayEnd = zone.AtStartOfDay(day.PlusDays(1)).ToInstant();
        var visits = await db.Appointments.AsNoTracking()
            .Where(a => a.Status == AppointmentStatus.NoShow && a.Start >= dayStart && a.Start < dayEnd)
            .OrderBy(a => a.Start).ThenBy(a => a.StaffMemberId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var undos = await UndosAsync(visits, cancellationToken).ConfigureAwait(false);
        return [.. visits.Zip(undos, (visit, undo) => new MarkedNoShow(visit, undo)).Where(m => m.Undo.Refusal is not (NoShowUndoRefusal.DayOver or NoShowUndoRefusal.NoRecord))];
    }

    public async Task<NoShowUndone> UndoAsync(Guid appointmentId, Guid? byUserId, CancellationToken cancellationToken = default)
    {
        // Its own transaction when the caller has none, so the lock holds and the waiver never stands without the undo.
        var own = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false) : null;
        try
        {
            // One after the other with a second click on the button and with the fee being added on another screen.
            if (await VisitLock.HoldAsync(db, appointmentId, cancellationToken).ConfigureAwait(false) == 0)
            {
                throw new AppointmentNotFoundException(appointmentId);
            }

            var undo = await FindUndoAsync(appointmentId, cancellationToken).ConfigureAwait(false) ?? throw new NoShowUndoRefusedException(NoShowUndoRefusal.NotNoShow);
            if (undo.Refusal is { } refusal)
            {
                throw new NoShowUndoRefusedException(refusal);
            }

            await RefuseKeptTimeAsync(appointmentId, cancellationToken).ConfigureAwait(false);

            if (undo.FeeToWaive is not null)
            {
                try
                {
                    await accounts.WaiveFeeAsync(appointmentId, localizer["Payments.Fee.WaivedByUndo"], byUserId, cancellationToken).ConfigureAwait(false);
                }
                catch (ClientAccountException ex) when (ex.Refusal == ClientAccountRefusal.AlreadySettled)
                {
                    // The till took the payment in the same instant.
                    throw new NoShowUndoRefusedException(NoShowUndoRefusal.FeePaid, ex);
                }
            }

            Appointment visit;
            try
            {
                visit = await booking.UndoNoShowAsync(appointmentId, byUserId, cancellationToken).ConfigureAwait(false);
            }
            catch (SlotNoLongerAvailableException ex)
            {
                throw new NoShowUndoRefusedException(NoShowUndoRefusal.TimeTaken, ex);
            }

            if (own is not null)
            {
                await own.CommitAsync(cancellationToken).ConfigureAwait(false);
            }

            logger.LogInformation("No-show of appointment {AppointmentId} undone by user {UserId}; fee waived: {FeeWaived}", appointmentId, byUserId, undo.FeeToWaive is not null);
            return new NoShowUndone(visit, visit.Status, undo.FeeToWaive);
        }
        finally
        {
            if (own is not null)
            {
                await own.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>One answer per visit, in the same order. Every visit given is a no-show.</summary>
    private async Task<IReadOnlyList<NoShowUndo>> UndosAsync(List<Appointment> visits, CancellationToken cancellationToken)
    {
        if (visits.Count == 0)
        {
            return [];
        }

        var zone = await TenantZone.ResolveAsync(tenantContext, tenantLookup, cancellationToken).ConfigureAwait(false);
        var now = clock.GetCurrentInstant();
        var ids = visits.Select(v => v.Id).ToArray();
        var history = (await db.AppointmentStatusChanges.AsNoTracking()
                .Where(c => ids.Contains(c.AppointmentId) && c.To == AppointmentStatus.NoShow)
                .ToListAsync(cancellationToken).ConfigureAwait(false))
            .ToLookup(c => c.AppointmentId);
        var fees = await LinesAsync(ids, [ClientAccountEntryKind.NoShowFee, ClientAccountEntryKind.FeePayment, ClientAccountEntryKind.FeeWaived, ClientAccountEntryKind.VisitRefund], cancellationToken).ConfigureAwait(false);
        var clientIds = visits.Select(v => v.ClientId).Distinct().ToArray();
        var erased = await db.Clients.AsNoTracking()
            .Where(c => clientIds.Contains(c.Id) && c.ErasedAt != null)
            .Select(c => c.Id)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        return [.. visits.Select(visit =>
        {
            var marking = NoShowUndoRules.Marking(history[visit.Id]);
            var own = fees[visit.Id].ToList();
            var fee = own.FirstOrDefault(l => l.Kind == ClientAccountEntryKind.NoShowFee);
            var settled = fee is null ? null : own.FirstOrDefault(l => l.RelatedEntryId == fee.Id);
            NoShowUndoRefusal? refusal = marking switch
            {
                null => NoShowUndoRefusal.NoRecord,
                _ when !NoShowUndoRules.IsSameDay(marking.At, now, zone) => NoShowUndoRefusal.DayOver,
                _ when settled?.Kind == ClientAccountEntryKind.FeePayment => NoShowUndoRefusal.FeePaid,
                _ when own.Any(l => l.Kind == ClientAccountEntryKind.VisitRefund) => NoShowUndoRefusal.MoneyGivenBack,
                _ when erased.Contains(visit.ClientId) => NoShowUndoRefusal.ClientErased,
                _ => null,
            };
            return new NoShowUndo(visit.Id, marking?.From, settled is null ? fee?.Money : null, refusal);
        })];
    }

    /// <summary>
    /// Somebody booked the time, cancelled, and it was offered to the waiting list: the client who got that message can
    /// still take it (ADR 0065). The database does not guard a promise, so it is asked for here.
    /// </summary>
    private async Task RefuseKeptTimeAsync(Guid appointmentId, CancellationToken cancellationToken)
    {
        var now = clock.GetCurrentInstant();
        var kept = await db.Appointments
            .Where(a => a.Id == appointmentId)
            .AnyAsync(a => db.WaitlistOffers.Any(o => o.StaffMemberId == a.StaffMemberId && o.EndedAt == null && o.HeldUntil > now && o.Start < a.End && o.End > a.Start), cancellationToken)
            .ConfigureAwait(false);
        if (kept)
        {
            throw new NoShowUndoRefusedException(NoShowUndoRefusal.TimeKept);
        }
    }

    private async Task<ILookup<Guid, ClientAccountEntry>> LinesAsync(IReadOnlyCollection<Guid> appointmentIds, ClientAccountEntryKind[] kinds, CancellationToken cancellationToken)
        => (await db.ClientAccountEntries.AsNoTracking()
                .Where(e => e.AppointmentId != null && appointmentIds.Contains(e.AppointmentId.Value) && kinds.Contains(e.Kind))
                .ToListAsync(cancellationToken).ConfigureAwait(false))
            .ToLookup(e => e.AppointmentId!.Value);
}