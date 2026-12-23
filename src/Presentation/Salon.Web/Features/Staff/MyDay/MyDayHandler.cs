using Microsoft.EntityFrameworkCore;
using NodaTime;
using Salon.Core.Appointments;
using Salon.Core.Cqrs;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Services.Tenancy;
using Salon.Web.Framework.Identity;

namespace Salon.Web.Features.Staff.MyDay;

/// <summary>
/// Reads one person's day through the tenant filter (ADR 0125). The person is the one the signed-in login belongs to,
/// asked of <see cref="ICurrentStaffMember"/> on this request; the query cannot name anybody. Of a client only the first
/// and last name are selected; phone, email, notes, health notes and prices are never read for this page.
/// </summary>
public sealed class MyDayHandler(
    ICurrentStaffMember currentStaffMember,
    SalonDbContext db,
    ITenantContext tenantContext,
    ITenantLookup tenantLookup,
    IClock clock) : IRequestHandler<MyDayQuery, MyDayModel?>
{
    public async Task<MyDayModel?> HandleAsync(MyDayQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var person = await currentStaffMember.GetAsync(cancellationToken);
        if (person is null)
        {
            return null;
        }

        var tenantId = tenantContext.TenantId ?? throw new TenantViolationException($"{nameof(MyDayQuery)} requires a tenant in scope.");
        var tenant = await tenantLookup.FindByIdAsync(tenantId, cancellationToken)
            ?? throw new InvalidOperationException($"Tenant {tenantId} is in scope but has no row.");
        var zone = DateTimeZoneProviders.Tzdb.GetZoneOrNull(tenant.TimeZoneId) ?? DateTimeZone.Utc;
        var today = clock.GetCurrentInstant().InZone(zone).Date;
        var first = today.PlusDays(-MyDayModel.DaysBack);
        var last = today.PlusDays(MyDayModel.DaysAhead);
        var day = LocalDate.Max(first, LocalDate.Min(last, request.Date ?? today));
        var (timeOff, moreTimeOff) = await TimeOffAsync(person.StaffMemberId, today, cancellationToken);

        return new MyDayModel(
            person.DisplayName,
            day,
            day == today,
            day > first ? MyDayController.DayPath(day.PlusDays(-1)) : null,
            day < last ? MyDayController.DayPath(day.PlusDays(1)) : null,
            MyDayController.Path,
            await VisitsAsync(person.StaffMemberId, day, zone, request.SeesVisitCards, cancellationToken),
            await WeekAsync(person.StaffMemberId, day, cancellationToken),
            timeOff,
            moreTimeOff);
    }

    private async Task<IReadOnlyList<MyVisit>> VisitsAsync(Guid staffMemberId, LocalDate day, DateTimeZone zone, bool seesCards, CancellationToken cancellationToken)
    {
        // A visit counts on the day it starts, as everywhere else; a cancelled one no longer holds the person's time.
        var start = zone.AtStartOfDay(day).ToInstant();
        var end = zone.AtStartOfDay(day.PlusDays(1)).ToInstant();
        var rows = await db.Appointments.AsNoTracking()
            .Where(a => a.StaffMemberId == staffMemberId && a.Start >= start && a.Start < end
                && a.Status != AppointmentStatus.CancelledByClient && a.Status != AppointmentStatus.CancelledBySalon)
            .OrderBy(a => a.Start).ThenBy(a => a.Id)
            .Select(a => new { a.Id, a.Start, a.End, a.GapStart, a.GapEnd, a.DurationMinutes, a.Status, a.ClientId, a.ServiceId })
            .ToListAsync(cancellationToken);
        if (rows.Count == 0)
        {
            return [];
        }

        var clientIds = rows.Select(r => r.ClientId).Distinct().ToArray();
        var serviceIds = rows.Select(r => r.ServiceId).Distinct().ToArray();
        var clients = await db.Clients.AsNoTracking()
            .Where(c => clientIds.Contains(c.Id))
            .Select(c => new { c.Id, c.FirstName, c.LastName })
            .ToDictionaryAsync(c => c.Id, c => $"{c.FirstName} {c.LastName}".Trim(), cancellationToken);
        var services = await db.Services.AsNoTracking()
            .Where(s => serviceIds.Contains(s.Id))
            .ToDictionaryAsync(s => s.Id, s => s.Name, cancellationToken);

        return rows
            .Select(r => new MyVisit(
                r.Id,
                r.Start.InZone(zone).TimeOfDay,
                r.End.InZone(zone).TimeOfDay,
                r.DurationMinutes,
                services.GetValueOrDefault(r.ServiceId, string.Empty),
                clients.GetValueOrDefault(r.ClientId, string.Empty),
                r.Status,
                seesCards ? MyDayController.CardPath(r.Id) : null)
            {
                Gap = r.GapStart is { } gapStart && r.GapEnd is { } gapEnd
                    ? (gapStart.InZone(zone).TimeOfDay, gapEnd.InZone(zone).TimeOfDay)
                    : null,
            })
            .ToArray();
    }

    private async Task<IReadOnlyList<MyWeekDay>> WeekAsync(Guid staffMemberId, LocalDate day, CancellationToken cancellationToken)
    {
        var monday = day.With(DateAdjusters.PreviousOrSame(IsoDayOfWeek.Monday));
        var sunday = monday.PlusDays(6);
        var hours = await db.WorkingHours.AsNoTracking()
            .Where(h => h.StaffMemberId == staffMemberId)
            .ToListAsync(cancellationToken);
        var off = await db.StaffTimeOff.AsNoTracking()
            .Where(t => t.StaffMemberId == staffMemberId && t.FromDate <= sunday && t.ToDate >= monday)
            .OrderBy(t => t.FromDate).ThenBy(t => t.Start)
            .ToListAsync(cancellationToken);

        return Enumerable.Range(0, 7)
            .Select(monday.PlusDays)
            .Select(date => new MyWeekDay(
                date,
                hours.Where(h => h.Day == date.DayOfWeek).OrderBy(h => h.Start).Select(h => h.Range).ToArray(),
                off.Where(t => t.FromDate <= date && t.ToDate >= date).Select(t => new MyTimeOff(t.FromDate, t.ToDate, t.Start, t.End)).FirstOrDefault(),
                date == day))
            .ToArray();
    }

    private async Task<(IReadOnlyList<MyTimeOff> Shown, int More)> TimeOffAsync(Guid staffMemberId, LocalDate today, CancellationToken cancellationToken)
    {
        // The reason is the salon's note and stays off this page; the dates and hours are what the person plans by.
        var coming = db.StaffTimeOff.AsNoTracking().Where(t => t.StaffMemberId == staffMemberId && t.ToDate >= today);
        var total = await coming.CountAsync(cancellationToken);
        var shown = await coming
            .OrderBy(t => t.FromDate).ThenBy(t => t.Start).ThenBy(t => t.Id)
            .Take(MyDayModel.TimeOffShown)
            .Select(t => new MyTimeOff(t.FromDate, t.ToDate, t.Start, t.End))
            .ToListAsync(cancellationToken);
        return (shown, total - shown.Count);
    }
}