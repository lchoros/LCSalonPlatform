using NodaTime;
using Salon.Core.Appointments;
using Salon.Core.Cqrs;
using Salon.Core.Domain;
using Salon.Core.Settings;
using Salon.Core.Tenancy;
using Salon.Services.Availability;
using Salon.Services.Settings;
using Salon.Services.Tenancy;

namespace Salon.Web.Framework.Booking.Times;

/// <summary>
/// Step 2 of the public flow (ADR 0014): the people who offer the service, two weeks of days, the slots of one day. Price
/// and duration are the chosen person's own (ADR 0018); under "anyone" the service default with "from" when people differ.
/// </summary>
public sealed class ChooseSlotHandler(
    ITenantContext tenantContext,
    ITenantLookup tenantLookup,
    ISettingService settings,
    IAvailabilityService availability,
    IVisitLineReader visitLines,
    IClock clock) : IRequestHandler<ChooseSlotQuery, ChooseSlotResult?>
{
    public const int DaysShown = 14;

    public async Task<ChooseSlotResult?> HandleAsync(ChooseSlotQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var visit = await visitLines.ReadAsync(request.ServiceId, request.StaffMemberId, request.Anyone, request.ExtraServiceIds, request.ExtraStaff, cancellationToken);
        if (visit is null)
        {
            return null;
        }

        // The tenant guard has already refused tenant-less requests; this only narrows the type.
        var tenantId = tenantContext.TenantId ?? throw new TenantViolationException($"{nameof(ChooseSlotQuery)} requires a tenant in scope.");
        var tenant = await tenantLookup.FindByIdAsync(tenantId, cancellationToken) ?? throw new InvalidOperationException($"Tenant {tenantId} is in scope but has no row.");
        var zone = DateTimeZoneProviders.Tzdb.GetZoneOrNull(tenant.TimeZoneId) ?? DateTimeZone.Utc;
        var rules = await settings.LoadAsync<BookingSettings>(cancellationToken);

        // Who does each service, and who could (ADR 0096): the same reading as the staff step's.
        var lines = visit.Lines.ToList();
        var staff = lines[0].Staff;
        var staffId = lines[0].StaffId;
        var needsChoice = lines.Any(l => l.NeedsStaffChoice);
        var duration = lines.Aggregate(Duration.Zero, (sum, l) => sum + l.Duration);
        var price = new Money(lines.Sum(l => l.Price.Amount), visit.Currency);
        var priceIsFrom = lines.Any(l => l.PriceIsFrom);

        // The strip is a window of up to two weeks that slides between today and the salon's booking horizon.
        var today = clock.GetCurrentInstant().InZone(zone).Date;
        var horizon = today.PlusDays(Math.Max(rules.MaxAdvanceDays, 0));
        var windowStart = request.From is { } from && from > today ? LocalDate.Min(from, horizon) : today;
        var last = LocalDate.Min(windowStart.PlusDays(DaysShown - 1), horizon);
        var dayCount = Period.DaysBetween(windowStart, last) + 1;
        // Until "who with" is answered the times are those of anyone who could do it (the owner, 2026-11-25): the
        // page shows them from the start, and the answer is asked for when the client goes on.
        var nobody = lines.Any(l => l.Staff.Count == 0);
        // A client's times: with the salon's setting on, start times that suit the diary (ADR 0111), and the processing
        // gap of another visit is free only with the salon's gap setting on (ADR 0135).
        var slots = nobody ? [] : await availability.GetVisitPlanAsync([.. lines.Select(l => new VisitPart(l.ServiceId, l.StaffId))], windowStart, last, SlotRule.Client, GapAudience.Online, cancellationToken);
        var byDay = slots.ToLookup(s => s.Start.InZone(zone).Date);

        var days = Enumerable.Range(0, dayCount).Select(windowStart.PlusDays).Select(d => new DayOption(d, byDay[d].Any())).ToList();
        var selected = request.Date is { } requested && requested >= windowStart && requested <= last
            ? requested
            : days.FirstOrDefault(d => d.HasSlots)?.Date ?? windowStart;

        var daySlots = byDay[selected].Select(s => new SlotOption(s.Start, s.Start.InZone(zone).TimeOfDay, s.StaffMemberIds[0])).ToList();
        var groups = Grouped(daySlots);
        // Only a start that is genuinely free right now counts; a stale or foreign one quietly deselects.
        var chosenSlot = request.Start is { } wantedStart ? daySlots.FirstOrDefault(s => s.Start == wantedStart) : null;
        var chosenPart = chosenSlot is null ? 0 : Math.Max(0, groups.ToList().FindIndex(g => g.Slots.Contains(chosenSlot)));

        // With a time tapped, each service's sheet offers only the people who can do it then (the owner, 2026-11-25):
        // the visit is planned once more for each person in that place, the other answers as they are. A person
        // already chosen stays in sight whatever the plan says, so an answer never vanishes from its own sheet.
        if (chosenSlot is not null)
        {
            for (var i = 0; i < lines.Count; i++)
            {
                var free = new List<StaffOption>();
                foreach (var person in lines[i].Staff)
                {
                    var asked = lines.Select((l, at) => new VisitPart(l.ServiceId, at == i ? person.Id : l.StaffId)).ToList();
                    if (person.Id == lines[i].StaffId || (await availability.GetVisitPlanAsync(asked, selected, selected, SlotRule.Client, GapAudience.Online, cancellationToken)).Any(s => s.Start == chosenSlot.Start))
                    {
                        free.Add(person);
                    }
                }

                lines[i] = lines[i] with { StaffAtTime = free };
            }
        }
        return new ChooseSlotResult(
            visit.ServiceId,
            visit.ServiceName,
            duration,
            price,
            priceIsFrom,
            days,
            selected,
            staff,
            staffId,
            daySlots,
            zone)
        {
            NeedsStaffChoice = needsChoice,
            DayAsked = request.Date == selected,
            AnyoneChosen = lines[0].Anyone && staff.Count > 0,
            // The waiting list is for one service (ADR 0055); it is not offered for a visit of several.
            WaitlistOffered = rules.PublicWaitlist && lines.Count == 1,
            Lines = lines,
            NobodyOffersAll = nobody,
            EarlierFrom = windowStart > today ? LocalDate.Max(today, windowStart.PlusDays(-DaysShown)) : null,
            LaterFrom = last < horizon ? last.PlusDays(1) : null,
            Groups = groups,
            Chosen = chosenSlot,
            ChosenGroup = chosenPart,
        };
    }

    /// <summary>Splits one day's free times into parts of the day, so a long list scans by lunch and after work.</summary>
    internal static IReadOnlyList<SlotGroup> Grouped(IReadOnlyList<SlotOption> slots)
    {
        var parts = new (string LabelKey, Func<LocalTime, bool> Holds)[]
        {
            ("Booking.Public.Slots.Morning", t => t.Hour < 12),
            ("Booking.Public.Slots.Midday", t => t.Hour is >= 12 and < 16),
            ("Booking.Public.Slots.Evening", t => t.Hour >= 16),
        };
        return parts
            .Select(p => new SlotGroup(p.LabelKey, slots.Where(s => p.Holds(s.LocalStart)).ToList()))
            .Where(g => g.Slots.Count > 0)
            .ToList();
    }
}