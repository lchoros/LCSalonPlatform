using Microsoft.EntityFrameworkCore;
using NodaTime;
using Salon.Core.Appointments;
using Salon.Core.Cqrs;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Services.Appointments;
using Salon.Services.Tenancy;

namespace Salon.Web.Features.Appointments.DayList;

/// <summary>
/// The booking service picks the day's active appointments; staff, client and service names come through the tenant
/// filter in three small lookups (a salon has tens of people and a day has tens of visits, not thousands). Health notes
/// are never read here (ADR 0011).
/// </summary>
public sealed class DayListHandler(
    SalonDbContext db,
    IBookingService booking,
    INoShowService noShows,
    IWaitlistOfferService waitlistOffers,
    ITenantContext tenantContext,
    ITenantLookup tenantLookup,
    IClock clock) : IRequestHandler<DayListQuery, DayBoard>
{
    public async Task<DayBoard> HandleAsync(DayListQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        // The tenant guard has already refused tenant-less requests; this only narrows the type.
        var tenantId = tenantContext.TenantId ?? throw new TenantViolationException($"{nameof(DayListQuery)} requires a tenant in scope.");
        var tenant = await tenantLookup.FindByIdAsync(tenantId, cancellationToken)
            ?? throw new InvalidOperationException($"Tenant {tenantId} is in scope but has no row.");
        var zone = DateTimeZoneProviders.Tzdb[tenant.TimeZoneId];
        var now = clock.GetCurrentInstant();
        var today = now.InZone(zone).Date;
        var day = request.Date ?? today;

        var appointments = await booking.GetDayAsync(day, cancellationToken);
        var kept = await waitlistOffers.KeptBetweenAsync(
            zone.AtStartOfDay(day).ToInstant(), zone.AtStartOfDay(day.PlusDays(1)).ToInstant(), now, cancellationToken);
        var marked = await noShows.MarkedTodayAsync(day, cancellationToken);
        var previews = await noShows.PreviewAsync(
            [.. appointments.Where(a => AppointmentStateMachine.CanTransition(a.Status, AppointmentStatus.NoShow)).Select(a => a.Id)], cancellationToken);
        var staffWithVisits = appointments.Concat(marked.Select(m => m.Visit)).Select(a => a.StaffMemberId).Distinct().ToArray();
        var staff = await db.StaffMembers.AsNoTracking()
            .Where(s => (s.IsActive && s.IsBookable) || staffWithVisits.Contains(s.Id))
            .OrderBy(s => s.SortOrder).ThenBy(s => s.DisplayName)
            .Select(s => new { s.Id, s.DisplayName, s.Colour })
            .ToListAsync(cancellationToken);

        var clientIds = appointments.Concat(marked.Select(m => m.Visit)).Select(a => a.ClientId).Concat(kept.Select(k => k.ClientId)).Distinct().ToArray();
        var clients = await db.Clients.AsNoTracking()
            .Where(c => clientIds.Contains(c.Id))
            .Select(c => new { c.Id, c.FirstName, c.LastName })
            .ToDictionaryAsync(c => c.Id, c => $"{c.FirstName} {c.LastName}", cancellationToken);
        var serviceIds = appointments.Concat(marked.Select(m => m.Visit)).Select(a => a.ServiceId).Concat(kept.Select(k => k.ServiceId)).Distinct().ToArray();
        var services = await db.Services.AsNoTracking()
            .Where(s => serviceIds.Contains(s.Id))
            .ToDictionaryAsync(s => s.Id, s => s.Name, cancellationToken);

        var columns = staff
            .Select(s => new StaffDay(
                s.Id,
                s.DisplayName,
                s.Colour,
                appointments.Where(a => a.StaffMemberId == s.Id)
                    .Select(a => new DayAppointment(
                        a.Id,
                        a.Start.InZone(zone).TimeOfDay,
                        a.End.InZone(zone).TimeOfDay,
                        clients.GetValueOrDefault(a.ClientId, string.Empty),
                        services.GetValueOrDefault(a.ServiceId, string.Empty),
                        a.Status)
                    {
                        NoShow = previews.GetValueOrDefault(a.Id),
                        Gap = a is { GapStart: { } gapStart, GapEnd: { } gapEnd }
                            ? (gapStart.InZone(zone).TimeOfDay, gapEnd.InZone(zone).TimeOfDay)
                            : null,
                    })
                    .ToArray(),
                kept.Where(k => k.StaffMemberId == s.Id)
                    .Select(k => new DayKeptTime(
                        k.OfferId,
                        k.Start.InZone(zone).TimeOfDay,
                        k.End.InZone(zone).TimeOfDay,
                        k.HeldUntil.InZone(zone).LocalDateTime,
                        k.HeldUntil.InZone(zone).Date == today,
                        clients.GetValueOrDefault(k.ClientId, string.Empty),
                        services.GetValueOrDefault(k.ServiceId, string.Empty)))
                    .ToArray())
            {
                NoShows = [.. marked.Where(m => m.Visit.StaffMemberId == s.Id)
                    .Select(m => new DayNoShow(
                        m.Visit.Start.InZone(zone).TimeOfDay,
                        m.Visit.End.InZone(zone).TimeOfDay,
                        clients.GetValueOrDefault(m.Visit.ClientId, string.Empty),
                        services.GetValueOrDefault(m.Visit.ServiceId, string.Empty),
                        m.Undo))],
            })
            .ToArray();

        return new DayBoard(day, columns);
    }
}