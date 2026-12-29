using Microsoft.EntityFrameworkCore;
using NodaTime;
using Salon.Core.Appointments;
using Salon.Core.Cqrs;
using Salon.Core.Domain;
using Salon.Core.Settings;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Services.Availability;
using Salon.Services.Catalog;
using Salon.Services.Clients;
using Salon.Services.Tenancy;

namespace Salon.Web.Features.Appointments.BookForClient;

/// <summary>
/// Reads through the tenant filter only: the client service for the picker (never health notes, ADR 0011), the catalogue
/// and staff tables for the selects, and the availability service for the slots (ADR 0012). A selection that no longer
/// exists (a service made inactive, a staff member deactivated) is simply dropped rather than failing the page.
/// </summary>
public sealed class BookForClientFormHandler(
    SalonDbContext db,
    IClientService clients,
    IAvailabilityService availability,
    IServiceOfferingResolver offerings,
    ITenantContext tenantContext,
    ITenantLookup tenantLookup,
    IClock clock) : IRequestHandler<BookForClientFormQuery, BookForClientForm>
{
    /// <summary>Enough to recognise the right person on a phone screen; a longer query narrows it further.</summary>
    public const int MaxMatches = 10;

    /// <summary>How far ahead the form looks for a free day when the chosen one has none (ADR 0092).</summary>
    public const int LookAheadDays = 30;

    public async Task<BookForClientForm> HandleAsync(BookForClientFormQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        // The tenant guard has already refused tenant-less requests; this only narrows the type.
        var tenantId = tenantContext.TenantId ?? throw new TenantViolationException($"{nameof(BookForClientFormQuery)} requires a tenant in scope.");
        var tenant = await tenantLookup.FindByIdAsync(tenantId, cancellationToken)
            ?? throw new InvalidOperationException($"Tenant {tenantId} is in scope but has no row.");
        var zone = DateTimeZoneProviders.Tzdb[tenant.TimeZoneId];
        var today = clock.GetCurrentInstant().InZone(zone).Date;
        var day = request.Date ?? today;
        var lastDay = BookingSettings.LastDeskDay(today);

        var matches = request.Query is { Length: > 0 }
            ? await clients.SearchAsync(request.Query, MaxMatches, cancellationToken)
            : [];
        ClientSummary? client = null;
        if (request.ClientId is { } clientId)
        {
            client = await db.Clients.AsNoTracking()
                .Where(c => c.Id == clientId)
                .Select(c => new ClientSummary(c.Id, c.FirstName, c.LastName, c.Phone, c.Email, c.IsActive))
                .FirstOrDefaultAsync(cancellationToken);
        }

        var services = await db.Services.AsNoTracking()
            .Where(s => s.IsActive)
            .OrderBy(s => s.SortOrder).ThenBy(s => s.Name)
            .Select(s => new ServiceOption(s.Id, s.Name, (int)s.Duration.TotalMinutes, s.Price, s.Currency))
            .ToListAsync(cancellationToken);
        var staff = await db.StaffMembers.AsNoTracking()
            .Where(s => s.IsActive && s.IsBookable)
            .OrderBy(s => s.SortOrder).ThenBy(s => s.DisplayName)
            .Select(s => new StaffOption(s.Id, s.DisplayName))
            .ToListAsync(cancellationToken);

        var serviceId = services.Any(s => s.Id == request.ServiceId) ? request.ServiceId : null;
        var staffMemberId = staff.Any(s => s.Id == request.StaffMemberId) ? request.StaffMemberId : null;
        // The back office is the desk: reception sees the processing gap of a visit and may book into it whatever the
        // salon's online setting says (ADR 0135).
        var slots = serviceId is { } chosenService
            ? (await availability.GetSlotsAsync(chosenService, staffMemberId, day, day, GapAudience.Desk, cancellationToken))
                .Select(s => new SlotOption(s.StaffMemberId, staff.First(p => p.Id == s.StaffMemberId).DisplayName, s.Start, s.Start.InZone(zone).TimeOfDay))
                .ToArray()
            : [];

        // Arriving from the diary's gap band (ADR 0146): the visit is read again through the tenant filter, so a visit
        // that moved, was cancelled or is another salon's shows nothing, nor does another person or "anyone"; the times
        // that start inside its gap are marked.
        var gap = request.GapOf is { } gapOf ? await GapAsync(gapOf, day, staffMemberId, staff, zone, cancellationToken) : null;
        if (gap is not null)
        {
            slots = [.. slots.Select(s => s with { InGap = s.StaffMemberId == gap.StaffMemberId && gap.Span.Contains(s.Start) })];
        }

        var offering = serviceId is { } chosen
            ? await SummarizeAsync(services.First(s => s.Id == chosen), staffMemberId is { } id ? staff.First(p => p.Id == id) : null, cancellationToken)
            : null;

        // Nothing free on the chosen day: look ahead, so the page can say when there is something (ADR 0092).
        LocalDate? nextFree = null;
        if (serviceId is { } wanted && slots.Length == 0 && offering is not { Offered: false } && day < lastDay)
        {
            var from = LocalDate.Max(day.PlusDays(1), today);
            var ahead = await availability.GetSlotsAsync(wanted, staffMemberId, from, from.PlusDays(LookAheadDays - 1), GapAudience.Desk, cancellationToken);
            nextFree = ahead.Select(s => (Instant?)s.Start).Min()?.InZone(zone).Date;
        }

        return new BookForClientForm(request.Query, matches, client, services, staff, serviceId, staffMemberId, day, slots, offering)
        {
            LastDay = lastDay,
            NextFreeDay = nextFree,
            GapOf = request.GapOf,
            Gap = gap,
        };
    }

    /// <summary>
    /// The live visit's gap when it lies on <paramref name="day"/> and its person is the one chosen; null otherwise. Under
    /// "anyone" each time goes to the least busy person (<see cref="AvailabilityCalculator.ForAnyStaff"/>), not to the gap,
    /// so there is no line to show.
    /// </summary>
    private async Task<GapWindow?> GapAsync(Guid appointmentId, LocalDate day, Guid? staffMemberId, IReadOnlyList<StaffOption> staff, DateTimeZone zone, CancellationToken cancellationToken)
    {
        var active = AppointmentStateMachine.Active.ToArray();
        var visit = await (from a in db.Appointments.AsNoTracking()
                           join c in db.Clients.AsNoTracking() on a.ClientId equals c.Id
                           where a.Id == appointmentId && a.GapStart != null && a.GapEnd != null && active.Contains(a.Status)
                           select new { a.StaffMemberId, a.GapStart, a.GapEnd, ClientFirstName = c.FirstName })
            .FirstOrDefaultAsync(cancellationToken);
        if (visit is null || staffMemberId != visit.StaffMemberId || staff.FirstOrDefault(p => p.Id == visit.StaffMemberId) is not { } person)
        {
            return null;
        }

        var span = new Interval(visit.GapStart!.Value, visit.GapEnd!.Value);
        var start = span.Start.InZone(zone);
        return start.Date == day
            ? new GapWindow(appointmentId, visit.StaffMemberId, visit.ClientFirstName, person.DisplayName, span, start.TimeOfDay, span.End.InZone(zone).TimeOfDay)
            : null;
    }

    /// <summary>The chosen person's own duration and price (ADR 0018); under "any", the list duration and the cheapest price with "from" when staff differ.</summary>
    private async Task<OfferingSummary> SummarizeAsync(ServiceOption service, StaffOption? person, CancellationToken cancellationToken)
    {
        if (person is null)
        {
            var span = (await offerings.PriceSpansAsync([service.Id], cancellationToken)).GetValueOrDefault(service.Id, new PriceSpan(service.Price, service.Price));
            return new OfferingSummary(service.DurationMinutes, new Money(span.Min, service.Currency), span.IsRange, true, null);
        }

        var offering = await offerings.ResolveAsync(service.Id, person.Id, cancellationToken);
        return new OfferingSummary((int)offering.Duration.TotalMinutes, new Money(offering.Price, offering.Currency), false, offering.Offers, person.DisplayName);
    }
}