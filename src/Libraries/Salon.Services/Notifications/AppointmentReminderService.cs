using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NodaTime;
using Npgsql;
using Salon.Core.Appointments;
using Salon.Core.Messaging;
using Salon.Core.Notifications;
using Salon.Core.Settings;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Services.Messaging;
using Salon.Services.Settings;
using Salon.Services.Tenancy;

namespace Salon.Services.Notifications;

/// <summary>Sends the appointment reminders that are due for the salon in scope (ADR 0020).</summary>
public interface IAppointmentReminderService
{
    /// <summary>
    /// Sends every reminder due at <paramref name="now"/> and returns how many visits were reminded (by SMS, email or both). Safe to
    /// call as often as wanted and from several workers: each reminder is claimed by a unique row before it is sent.
    /// </summary>
    Task<int> SendDueAsync(Instant now, CancellationToken cancellationToken = default);
}

internal sealed class AppointmentReminderService(
    SalonDbContext db,
    ITenantContext tenantContext,
    ITenantLookup tenantLookup,
    ISettingService settings,
    AppointmentMessageReader reader,
    AppointmentNotifier notifier,
    IPublicUrlBuilder urls,
    ILogger<AppointmentReminderService> logger) : IAppointmentReminderService
{
    public async Task<int> SendDueAsync(Instant now, CancellationToken cancellationToken = default)
    {
        var tenantId = tenantContext.TenantId ?? throw new TenantViolationException("Reminders are sent per salon; a tenant must be in scope.");
        var notification = await settings.LoadAsync<NotificationSettings>(cancellationToken).ConfigureAwait(false);
        var plan = ReminderRules.Plan(notification).OrderBy(p => p.Lead).ToList();
        if (plan.Count == 0)
        {
            return 0;
        }

        var tenant = await tenantLookup.FindByIdAsync(tenantId, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Tenant {tenantId} does not exist.");
        var zone = DateTimeZoneProviders.Tzdb.GetZoneOrNull(tenant.TimeZoneId) ?? DateTimeZone.Utc;

        // A reminder is never sent before start minus its lead time, so nothing further away than the longest lead can be due.
        var from = now + ReminderRules.MinimumNotice;
        var to = now + plan[^1].Lead;
        var active = AppointmentStateMachine.Active.ToArray();
        var appointments = await db.Appointments.AsNoTracking()
            .Where(a => active.Contains(a.Status) && a.Start >= from && a.Start <= to)
            .OrderBy(a => a.Start)
            .Select(a => new DueAppointment(a.Id, a.ClientId, a.ServiceId, a.StaffMemberId, a.Start, a.CreatedAt, a.PublicToken))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        if (appointments.Count == 0)
        {
            return 0;
        }

        var ids = appointments.Select(a => a.Id).ToArray();
        var rows = await db.AppointmentReminders.AsNoTracking()
            .Where(r => ids.Contains(r.AppointmentId))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var handled = rows.Select(r => (r.AppointmentId, r.Kind, r.AppointmentStart)).ToHashSet();
        // Refused earlier and still owed (ADR 0152), for the time the visit has now.
        var owed = rows.Where(r => r.Owed != ReminderChannels.None).ToLookup(r => (r.AppointmentId, r.AppointmentStart));
        // A move is a history row whose status did not change (ADR 0016); the salon has just told the client the new time.
        var movedAt = (await db.AppointmentStatusChanges.AsNoTracking()
                .Where(c => ids.Contains(c.AppointmentId) && c.From == c.To)
                .GroupBy(c => c.AppointmentId)
                .Select(g => new { AppointmentId = g.Key, At = g.Max(c => c.At) })
                .ToListAsync(cancellationToken).ConfigureAwait(false))
            .ToDictionary(m => m.AppointmentId, m => m.At);

        var sent = 0;
        foreach (var appointment in appointments)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var bookedAt = movedAt.TryGetValue(appointment.Id, out var moved) && moved > appointment.CreatedAt ? moved : appointment.CreatedAt;
            var due = plan
                .Where(p => !handled.Contains((appointment.Id, p.Kind, appointment.Start)))
                .Where(p => ReminderRules.IsDue(
                    ReminderRules.SendAt(appointment.Start, p.Lead, notification.QuietHoursStartMinute, notification.QuietHoursEndMinute, zone),
                    now,
                    appointment.Start,
                    bookedAt))
                .Select(p => p.Kind)
                .ToList();
            var waiting = owed[(appointment.Id, appointment.Start)].ToList();
            if (due.Count == 0)
            {
                var again = waiting.FirstOrDefault(r => plan.Any(p => p.Kind == r.Kind)
                    && ReminderRules.MayTryAgain(r.Attempts, r.RetriedAt ?? r.CreatedAt, now, appointment.Start, notification.QuietHoursStartMinute, notification.QuietHoursEndMinute, zone));
                if (again is not null && await TryAgainAsync(tenant, zone, appointment, again, now, cancellationToken).ConfigureAwait(false))
                {
                    sent++;
                }

                continue;
            }

            // The reminder due now says all that one still waiting would have said.
            foreach (var replaced in waiting)
            {
                await TakeOwedAsync(replaced, now, isTry: false, cancellationToken).ConfigureAwait(false);
            }

            // Two reminders due in one pass (the task was down, or quiet hours pushed them together) are one message:
            // the one closest to the visit is sent, the others are recorded so they never go out later.
            if (await SendOneAsync(tenant, zone, appointment, due[0], now, cancellationToken).ConfigureAwait(false))
            {
                sent++;
            }

            foreach (var superseded in due.Skip(1))
            {
                await ClaimAsync(tenantId, appointment, superseded, ReminderOutcome.Superseded, now, cancellationToken).ConfigureAwait(false);
            }
        }

        return sent;
    }

    private async Task<bool> SendOneAsync(TenantInfo tenant, DateTimeZone zone, DueAppointment appointment, ReminderKind kind, Instant now, CancellationToken cancellationToken)
    {
        var claim = await ClaimAsync(tenant.Id, appointment, kind, ReminderOutcome.Pending, now, cancellationToken).ConfigureAwait(false);
        if (claim is null)
        {
            return false;
        }

        var data = await reader.ReadAsync(appointment.Id, cancellationToken).ConfigureAwait(false);
        if (data is null || (data.ClientPhone is null && data.ClientEmail is null))
        {
            await FinishAsync(claim, ReminderOutcome.NoPhone, cancellationToken).ConfigureAwait(false);
            return false;
        }

        if (data.IsLaterPartOfVisit)
        {
            // The reminder for the first part of the visit names every service (ADR 0095).
            await FinishAsync(claim, ReminderOutcome.PartOfVisit, cancellationToken).ConfigureAwait(false);
            return false;
        }

        var (handed, owed, failed) = await HandOverAsync(tenant, zone, appointment, data, kind, ReminderChannels.All, cancellationToken).ConfigureAwait(false);
        claim.Owed = owed;

        // Nothing went out: a sender threw, or the only address is an email and the salon has emails switched off.
        await FinishAsync(claim, handed ? ReminderOutcome.Sent : failed ? ReminderOutcome.Failed : ReminderOutcome.NoPhone, cancellationToken).ConfigureAwait(false);
        return handed;
    }

    /// <summary>
    /// Hands a refused reminder over once more, on the channels that are still owed it (ADR 0152). True when this is what
    /// reminded the client; false when it was refused again, or when another channel had already reached them.
    /// </summary>
    private async Task<bool> TryAgainAsync(TenantInfo tenant, DateTimeZone zone, DueAppointment appointment, AppointmentReminder row, Instant now, CancellationToken cancellationToken)
    {
        if (!await TakeOwedAsync(row, now, isTry: true, cancellationToken).ConfigureAwait(false)
            || await reader.ReadAsync(appointment.Id, cancellationToken).ConfigureAwait(false) is not { } data)
        {
            return false;
        }

        var (handed, owed, _) = await HandOverAsync(tenant, zone, appointment, data, row.Kind, row.Owed, cancellationToken).ConfigureAwait(false);
        var outcome = handed ? ReminderOutcome.Sent : row.Outcome;
        await db.AppointmentReminders.Where(r => r.Id == row.Id)
            .ExecuteUpdateAsync(r => r.SetProperty(x => x.Owed, owed).SetProperty(x => x.Outcome, outcome), cancellationToken)
            .ConfigureAwait(false);
        return handed && row.Outcome != ReminderOutcome.Sent;
    }

    /// <summary>
    /// Takes what is owed off the row before anything is sent, so two workers never both send it and a try that breaks
    /// off is not repeated. False when another pass was first.
    /// </summary>
    private async Task<bool> TakeOwedAsync(AppointmentReminder row, Instant now, bool isTry, CancellationToken cancellationToken)
    {
        var attempts = isTry ? row.Attempts + 1 : row.Attempts;
        Instant? retriedAt = isTry ? now : row.RetriedAt;
        return await db.AppointmentReminders
            .Where(r => r.Id == row.Id && r.Attempts == row.Attempts && r.Owed == row.Owed)
            .ExecuteUpdateAsync(
                r => r.SetProperty(x => x.Owed, ReminderChannels.None).SetProperty(x => x.Attempts, attempts).SetProperty(x => x.RetriedAt, retriedAt),
                cancellationToken)
            .ConfigureAwait(false) == 1;
    }

    /// <summary>The reminder on each of <paramref name="channels"/>: whether one took it, which are still owed it, and whether one failed.</summary>
    private async Task<(bool Handed, ReminderChannels Owed, bool Failed)> HandOverAsync(TenantInfo tenant, DateTimeZone zone, DueAppointment appointment, AppointmentMessageData data, ReminderKind kind, ReminderChannels channels, CancellationToken cancellationToken)
    {
        // Admin bookings have no public page yet (ADR 0014); their link leads to the salon's booking page instead.
        var link = appointment.PublicToken is { } token ? urls.CancelBookingUrl(tenant.Slug, token) : urls.BookingUrl(tenant.Slug);
        var tokens = BookingSmsTokens.Confirmation(tenant.Name, data.ClientFirstName, data.ServiceName, data.StaffName, appointment.Start, zone, CultureInfo.GetCultureInfo(tenant.Culture), link);

        // Each channel on its own (ADR 0025): a mail server that is down must not cost the client their text, or the
        // other way round. A refusal is tried again later; a message that may have gone is not (ADR 0152).
        var handed = false;
        var failed = false;
        var owed = ReminderChannels.None;
        foreach (var (flag, channel) in new[] { (ReminderChannels.Text, MessageChannel.Sms), (ReminderChannels.Email, MessageChannel.Email) })
        {
            if (!channels.HasFlag(flag))
            {
                continue;
            }

            try
            {
                if (await notifier.SendAsync(channel, MessageTemplateCatalog.BookingReminder, data, tokens, cancellationToken).ConfigureAwait(false))
                {
                    handed = true;
                }
            }
            catch (Exception ex) when (!(ex is OperationCanceledException && cancellationToken.IsCancellationRequested))
            {
                failed = true;
                var refused = SendFailure.WasRefused(ex);
                owed |= refused ? flag : ReminderChannels.None;
                logger.LogError(ex, "Reminder {Kind} for appointment {AppointmentId} could not be sent by {Channel}; certainly not sent: {Refused}", kind, appointment.Id, AppointmentNotifier.ChannelName(channel), refused);
            }
        }

        return (handed, owed, failed);
    }

    /// <summary>Writes the unique row for this reminder; null when another pass or worker already holds it.</summary>
    private async Task<AppointmentReminder?> ClaimAsync(Guid tenantId, DueAppointment appointment, ReminderKind kind, ReminderOutcome outcome, Instant now, CancellationToken cancellationToken)
    {
        var claim = new AppointmentReminder
        {
            TenantId = tenantId,
            AppointmentId = appointment.Id,
            Kind = kind,
            AppointmentStart = appointment.Start,
            Outcome = outcome,
            CreatedAt = now,
        };
        db.AppointmentReminders.Add(claim);
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return claim;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.Entry(claim).State = EntityState.Detached;
            return null;
        }
    }

    private async Task FinishAsync(AppointmentReminder claim, ReminderOutcome outcome, CancellationToken cancellationToken)
    {
        claim.Outcome = outcome;
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private sealed record DueAppointment(Guid Id, Guid ClientId, Guid ServiceId, Guid StaffMemberId, Instant Start, Instant CreatedAt, string? PublicToken);
}