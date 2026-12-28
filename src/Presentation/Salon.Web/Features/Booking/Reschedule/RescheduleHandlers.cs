using Microsoft.EntityFrameworkCore;
using NodaTime;
using Salon.Core.Cqrs;
using Salon.Core.Payments;
using Salon.Core.Settings;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Services.Appointments;
using Salon.Services.Availability;
using Salon.Services.Booking;
using Salon.Services.Catalog;
using Salon.Services.Settings;
using Salon.Services.Tenancy;
using Salon.Web.Framework.Booking.Times;

namespace Salon.Web.Features.Booking.Reschedule;

public sealed class RescheduleOptionsHandler(
    SalonDbContext db,
    ITenantContext tenantContext,
    ITenantLookup tenantLookup,
    ISettingService settings,
    IPublicBookingService publicBooking,
    IAvailabilityService availability,
    IServiceOfferingResolver offerings,
    IClock clock) : IRequestHandler<RescheduleQuery, RescheduleOptions>
{
    public async Task<RescheduleOptions> HandleAsync(RescheduleQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        // The tenant guard has already refused tenant-less requests; this only narrows the type.
        var tenantId = tenantContext.TenantId ?? throw new TenantViolationException($"{nameof(RescheduleQuery)} requires a tenant in scope.");
        var tenant = await tenantLookup.FindByIdAsync(tenantId, cancellationToken) ?? throw new InvalidOperationException($"Tenant {tenantId} is in scope but has no row.");
        var zone = DateTimeZoneProviders.Tzdb.GetZoneOrNull(tenant.TimeZoneId) ?? DateTimeZone.Utc;

        // Through the tenant filter: another salon's link is simply unknown here.
        var appointment = await publicBooking.FindByTokenAsync(request.Token, cancellationToken);
        if (appointment is null)
        {
            return RescheduleOptions.Without(null, RescheduleState.Invalid, tenant.Name, zone);
        }

        var now = clock.GetCurrentInstant();
        if (!appointment.IsActive)
        {
            return RescheduleOptions.Without(appointment, RescheduleState.NotActive, tenant.Name, zone);
        }

        if (appointment.Start <= now)
        {
            return RescheduleOptions.Without(appointment, RescheduleState.TooLate, tenant.Name, zone);
        }

        if (appointment.ServiceCount > 1)
        {
            return RescheduleOptions.Without(appointment, RescheduleState.SeveralServices, tenant.Name, zone);
        }

        var policy = await settings.LoadAsync<CancellationPolicySettings>(cancellationToken);
        if (CancellationPolicy.IsInsideNotice(appointment.Start, now, policy.FreeChangeHours))
        {
            return RescheduleOptions.Without(appointment, RescheduleState.InsideNotice, tenant.Name, zone) with { FreeChangeHours = policy.FreeChangeHours };
        }

        var bookable = await db.StaffMembers.AsNoTracking()
            .Where(s => s.IsActive && s.IsBookable)
            .OrderBy(s => s.SortOrder).ThenBy(s => s.DisplayName).ThenBy(s => s.Id)
            .Select(s => new RescheduleStaff(s.Id, s.DisplayName))
            .ToListAsync(cancellationToken);
        var offered = await offerings.ResolveAsync(appointment.ServiceId, bookable.Select(s => s.Id).ToArray(), cancellationToken);
        var staff = bookable.Where(s => offered[s.Id].Offers).ToList();

        // By default the person the visit is with now; "any" widens it; someone no longer bookable falls back to anyone.
        Guid? staffId = request.Staff switch
        {
            null or "" => appointment.StaffMemberId,
            RescheduleQuery.AnyStaff => null,
            _ => Guid.TryParse(request.Staff, out var parsed) ? parsed : appointment.StaffMemberId,
        };
        if (staffId is { } wanted && staff.All(s => s.Id != wanted))
        {
            staffId = null;
        }

        var rules = await settings.LoadAsync<BookingSettings>(cancellationToken);
        var today = now.InZone(zone).Date;
        var current = appointment.Start.InZone(zone).Date;
        var asked = request.Date ?? request.Tapped?.InZone(zone).Date;
        // As far ahead as a new booking reaches, over the same days (ADR 0167); opened where the visit is.
        var window = request.From is { } from
            ? DayWindow.StartingOn(from, today, rules.OnlineAdvanceDays())
            : DayWindow.Holding(asked ?? current, today, rules.OnlineAdvanceDays());
        // The time this visit holds now is free for it (the engine ignores it), but offering it back would be no change.
        // The client's own times: with the salon's setting on, start times that suit the diary (ADR 0111), and the
        // processing gap of another visit is free only with the salon's gap setting on (ADR 0135).
        IReadOnlyList<Slot> free;
        try
        {
            free = await availability.GetSlotsAsync(appointment.ServiceId, staffId, window.First, window.Last, appointment.Id, SlotRule.Client, GapAudience.Online, cancellationToken);
        }
        catch (NoLongerBookableException)
        {
            return RescheduleOptions.Without(appointment, RescheduleState.NoLongerBookable, tenant.Name, zone);
        }

        var slots = free.Where(s => s.Start != appointment.Start).ToList();
        var byDay = slots.ToLookup(s => s.Start.InZone(zone).Date);

        var days = window.Days(d => byDay[d].Any());
        var selected = asked is { } requested && window.Holds(requested)
            ? requested
            : window.Holds(current) && byDay[current].Any()
                ? current
                : days.FirstOrDefault(d => d.HasSlots)?.Date ?? window.First;

        return new RescheduleOptions(
            appointment,
            RescheduleState.Choose,
            tenant.Name,
            zone,
            days,
            selected,
            staff,
            staffId,
            byDay[selected].Select(s => new RescheduleSlot(s.Start, s.Start.InZone(zone).TimeOfDay)).DistinctBy(s => s.Start).ToList())
        {
            EarlierFrom = window.EarlierFrom,
            LaterFrom = window.LaterFrom,
        };
    }
}

public sealed class RescheduleHandler(IPublicBookingService publicBooking) : IRequestHandler<RescheduleCommand, PublicReschedule>
{
    public Task<PublicReschedule> HandleAsync(RescheduleCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return publicBooking.RescheduleByTokenAsync(request.Token, request.StaffMemberId, request.NewStart, cancellationToken);
    }
}