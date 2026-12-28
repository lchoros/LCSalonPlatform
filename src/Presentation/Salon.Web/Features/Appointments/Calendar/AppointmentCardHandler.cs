using Microsoft.EntityFrameworkCore;
using NodaTime;
using Salon.Core.Appointments;
using Salon.Core.Cqrs;
using Salon.Core.Settings;
using Salon.Core.Staff;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Services.Appointments;
using Salon.Services.Availability;
using Salon.Services.Payments;
using Salon.Services.Tenancy;

namespace Salon.Web.Features.Appointments.Calendar;

/// <summary>
/// Reads through the tenant filter: the appointment, its client's name (never health notes, ADR 0011), service and staff,
/// then asks the availability engine for the free times of the chosen person and day with this appointment not counted
/// as busy (ADR 0016). A visit of a service retired since is measured by itself, and a person who takes no more bookings is
/// not offered to move to (ADR 0167).
/// </summary>
public sealed class AppointmentCardHandler(
    SalonDbContext db,
    IAvailabilityService availability,
    IClientAccountService accounts,
    INoShowService noShows,
    ITenantContext tenantContext,
    ITenantLookup tenantLookup,
    IClock clock) : IRequestHandler<AppointmentCardQuery, AppointmentCard>
{
    public async Task<AppointmentCard> HandleAsync(AppointmentCardQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        // The tenant guard has already refused tenant-less requests; this only narrows the type.
        var tenantId = tenantContext.TenantId ?? throw new TenantViolationException($"{nameof(AppointmentCardQuery)} requires a tenant in scope.");
        var tenant = await tenantLookup.FindByIdAsync(tenantId, cancellationToken)
            ?? throw new InvalidOperationException($"Tenant {tenantId} is in scope but has no row.");
        var zone = DateTimeZoneProviders.Tzdb[tenant.TimeZoneId];

        var appointment = await db.Appointments.AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == request.AppointmentId, cancellationToken)
            ?? throw new AppointmentNotFoundException(request.AppointmentId);

        var clientName = await db.Clients.AsNoTracking()
            .Where(c => c.Id == appointment.ClientId)
            .Select(c => c.FirstName + " " + c.LastName)
            .FirstOrDefaultAsync(cancellationToken) ?? string.Empty;
        var serviceName = await db.Services.AsNoTracking()
            .Where(s => s.Id == appointment.ServiceId)
            .Select(s => s.Name)
            .FirstOrDefaultAsync(cancellationToken) ?? string.Empty;
        var people = await db.StaffMembers.AsNoTracking()
            .Where(s => (s.IsActive && s.IsBookable) || s.Id == appointment.StaffMemberId)
            .OrderBy(s => s.SortOrder).ThenBy(s => s.DisplayName)
            .Select(s => new { Person = new CalendarStaff(s.Id, s.DisplayName, s.Colour), TakesBookings = s.IsActive && s.IsBookable })
            .ToListAsync(cancellationToken);
        var staff = people.Select(p => p.Person).ToList();
        var movable = people.Where(p => p.TakesBookings).Select(p => p.Person).ToList();
        var own = staff.FirstOrDefault(s => s.Id == appointment.StaffMemberId);

        var start = appointment.Start.InZone(zone);
        var isActive = AppointmentStateMachine.IsActive(appointment.Status);
        // The person asked for, else the visit's own, else the first one there is: never somebody it cannot go to.
        var moveStaffId = (movable.Find(s => s.Id == request.MoveStaffId) ?? movable.Find(s => s.Id == appointment.StaffMemberId) ?? movable.FirstOrDefault())?.Id
            ?? appointment.StaffMemberId;
        var moveDate = request.MoveDate ?? start.Date;

        IReadOnlyList<MoveSlot> slots = [];
        if (isActive)
        {
            try
            {
                // The diary is the desk: reception can see the processing gap of a visit and drop this one into it
                // whatever the salon's online setting says (ADR 0135).
                slots = (await availability.GetSlotsAsync(appointment.ServiceId, moveStaffId, moveDate, moveDate, appointment.Id, GapAudience.Desk, cancellationToken))
                    .Where(s => !(s.StaffMemberId == appointment.StaffMemberId && s.Start == appointment.Start))
                    .Select(s => new MoveSlot(s.Start, s.Start.InZone(zone).TimeOfDay))
                    .ToArray();
            }
            catch (InvalidOperationException)
            {
                // Switched off between the two reads: the visit stays as it is and offers no times.
            }
        }

        var deposit = await accounts.GetDepositAsync(appointment.Id, cancellationToken);

        var today = clock.GetCurrentInstant().InZone(zone).Date;
        return new AppointmentCard(
            appointment.Id,
            start.Date,
            start.TimeOfDay,
            appointment.End.InZone(zone).TimeOfDay,
            clientName,
            serviceName,
            own?.DisplayName ?? string.Empty,
            appointment.StaffMemberId,
            own?.Colour ?? StaffMember.DefaultColour,
            appointment.Status,
            appointment.Price,
            appointment.Notes,
            CardActions.For(appointment.Status),
            isActive,
            movable,
            moveStaffId,
            moveDate,
            slots,
            appointment.ClientId,
            (await accounts.GetAccountAsync(appointment.ClientId, cancellationToken)).Owed,
            deposit?.Due,
            deposit?.Deposit is { IsHeld: true } held ? held.Amount : null)
        {
            Today = today,
            LastDay = BookingSettings.LastDeskDay(today),
            Chosen = request.MoveStart is { } tapped ? slots.FirstOrDefault(s => s.Start == tapped) : null,
            NoShow = AppointmentStateMachine.CanTransition(appointment.Status, AppointmentStatus.NoShow)
                ? (await noShows.PreviewAsync([appointment.Id], cancellationToken)).GetValueOrDefault(appointment.Id)
                : null,
            UndoNoShow = await noShows.FindUndoAsync(appointment.Id, cancellationToken),
            GiveBack = isActive || appointment.Status == AppointmentStatus.Completed ? null : deposit?.GiveBack,
            History = await HistoryAsync(appointment, staff, zone, cancellationToken),
            Gap = appointment is { GapStart: { } gapStart, GapEnd: { } gapEnd }
                ? (gapStart.InZone(zone).TimeOfDay, gapEnd.InZone(zone).TimeOfDay)
                : null,
            GapMinutes = appointment is { GapStart: { } from, GapEnd: { } to } ? (int)(to - from).TotalMinutes : null,
        };
    }

    /// <summary>
    /// The rows the diary keeps for every booking, move and change of status (ADR 0012), oldest first, read as lines a
    /// person can follow (ADR 0091): what happened, when in the salon's time, and which login did it — nobody named when
    /// the client did it online or a job did.
    /// </summary>
    private async Task<IReadOnlyList<VisitHistoryLine>> HistoryAsync(Appointment appointment, List<CalendarStaff> staff, DateTimeZone zone, CancellationToken cancellationToken)
    {
        var changes = await db.AppointmentStatusChanges.AsNoTracking()
            .Where(c => c.AppointmentId == appointment.Id)
            .OrderBy(c => c.At).ThenBy(c => c.Id)
            .ToListAsync(cancellationToken);

        var userIds = changes.Where(c => c.ByUserId != null).Select(c => c.ByUserId!.Value).Distinct().ToList();
        var users = userIds.Count == 0
            ? []
            : await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName, cancellationToken);

        // A person a visit was moved from may no longer be bookable, so the list of the move form does not always hold them.
        var names = staff.ToDictionary(s => s.Id, s => s.DisplayName);
        var missing = changes
            .SelectMany(c => new[] { c.MovedFromStaffMemberId, c.MovedToStaffMemberId })
            .Where(id => id != null && !names.ContainsKey(id.Value))
            .Select(id => id!.Value)
            .Distinct()
            .ToList();
        if (missing.Count > 0)
        {
            foreach (var person in await db.StaffMembers.AsNoTracking().Where(s => missing.Contains(s.Id)).Select(s => new { s.Id, s.DisplayName }).ToListAsync(cancellationToken))
            {
                names[person.Id] = person.DisplayName;
            }
        }

        return [.. changes.Select(change =>
        {
            var kind = VisitHistoryRules.KindOf(change.From, change.To, appointment.Source, change.Reason);
            return new VisitHistoryLine(
                change.At.InZone(zone).LocalDateTime,
                kind,
                change.ByUserId is { } by ? users.GetValueOrDefault(by) : null,
                VisitHistoryRules.ShowsReason(kind) ? change.Reason : null,
                Place(change.MovedFromStart, change.MovedFromStaffMemberId),
                Place(change.MovedToStart, change.MovedToStaffMemberId));
        })];

        VisitPlace? Place(Instant? start, Guid? staffMemberId)
            => start is { } at ? new VisitPlace(at.InZone(zone).LocalDateTime, staffMemberId is { } id ? names.GetValueOrDefault(id) : null) : null;
    }
}