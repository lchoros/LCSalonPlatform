using Microsoft.EntityFrameworkCore;
using NodaTime;
using Salon.Core.Appointments;
using Salon.Core.Catalog;
using Salon.Core.Settings;
using Salon.Core.Staff;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Services.Appointments;
using Salon.Services.Catalog;
using Salon.Services.Settings;
using Salon.Services.Tenancy;

namespace Salon.Services.Availability;

internal sealed class AvailabilityService(
    SalonDbContext db,
    ITenantContext tenantContext,
    ITenantLookup tenantLookup,
    ISettingService settingService,
    IServiceOfferingResolver offerings,
    IClock clock) : IAvailabilityService
{
    public Task<IReadOnlyList<Slot>> GetSlotsAsync(Guid serviceId, Guid? staffMemberId, LocalDate fromDate, LocalDate toDate, GapAudience audience, CancellationToken cancellationToken = default)
        => GetSlotsAsync(serviceId, staffMemberId, fromDate, toDate, null, audience, cancellationToken);

    public Task<IReadOnlyList<Slot>> GetSlotsAsync(Guid serviceId, Guid? staffMemberId, LocalDate fromDate, LocalDate toDate, Guid? excludeAppointmentId, GapAudience audience, CancellationToken cancellationToken = default)
        => SlotsAsync([serviceId], staffMemberId, fromDate, toDate, excludeAppointmentId, SlotRule.Grid, audience, cancellationToken);

    public Task<IReadOnlyList<Slot>> GetSlotsAsync(Guid serviceId, Guid? staffMemberId, LocalDate fromDate, LocalDate toDate, Guid? excludeAppointmentId, SlotRule rule, GapAudience audience, CancellationToken cancellationToken = default)
        => SlotsAsync([serviceId], staffMemberId, fromDate, toDate, excludeAppointmentId, rule, audience, cancellationToken);

    public Task<IReadOnlyList<Slot>> GetVisitSlotsAsync(IReadOnlyList<Guid> serviceIds, Guid? staffMemberId, LocalDate fromDate, LocalDate toDate, GapAudience audience, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(serviceIds);
        if (serviceIds.Count == 0 || serviceIds.Distinct().Count() != serviceIds.Count)
        {
            throw new ArgumentException("A visit needs at least one service and each service once.", nameof(serviceIds));
        }

        return SlotsAsync(serviceIds, staffMemberId, fromDate, toDate, null, SlotRule.Grid, audience, cancellationToken);
    }

    public Task<IReadOnlyList<VisitSlot>> GetVisitPlanAsync(IReadOnlyList<VisitPart> parts, LocalDate fromDate, LocalDate toDate, GapAudience audience, CancellationToken cancellationToken = default)
        => GetVisitPlanAsync(parts, fromDate, toDate, SlotRule.Grid, audience, cancellationToken);

    public async Task<IReadOnlyList<VisitSlot>> GetVisitPlanAsync(IReadOnlyList<VisitPart> parts, LocalDate fromDate, LocalDate toDate, SlotRule rule, GapAudience audience, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(parts);
        var serviceIds = parts.Select(p => p.ServiceId).ToList();
        if (serviceIds.Count == 0 || serviceIds.Distinct().Count() != serviceIds.Count)
        {
            throw new ArgumentException("A visit needs at least one service and each service once.", nameof(parts));
        }

        if (toDate < fromDate)
        {
            throw new ArgumentException("The date range ends before it starts.", nameof(toDate));
        }

        // One person for every part, or nobody named at all for a single service: the plain engine answers.
        if (parts.Count == 1 || (parts[0].StaffMemberId is { } one && parts.All(p => p.StaffMemberId == one)))
        {
            var alone = await SlotsAsync(serviceIds, parts[0].StaffMemberId, fromDate, toDate, null, rule, audience, cancellationToken).ConfigureAwait(false);
            return [.. alone.Select(s => new VisitSlot(s.Start, s.End, [.. parts.Select(_ => s.StaffMemberId)]))];
        }

        var zone = await TenantZone.ResolveAsync(tenantContext, tenantLookup, cancellationToken).ConfigureAwait(false);
        var listed = await db.Services.AsNoTracking().Where(s => serviceIds.Contains(s.Id) && s.IsActive)
            .Select(s => new { s.Id, s.ProcessingMinutes, s.ProcessingStartsAfterMinutes })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var active = listed.Select(s => s.Id).ToList();
        if (serviceIds.FirstOrDefault(id => !active.Contains(id)) is { } missing && missing != Guid.Empty)
        {
            throw new NoLongerBookableException($"Service {missing} does not exist or is not active in this salon.");
        }

        var settings = await settingService.LoadAsync<BookingSettings>(cancellationToken).ConfigureAwait(false);
        if (WithinReach(audience, settings, zone, fromDate, toDate) is not { } reach)
        {
            return [];
        }

        toDate = reach;
        // ADR 0135: each part carries its own service's processing window, and only when this caller may book into one.
        var gapsBookable = GapsBookable(audience, settings);
        var gaps = listed.ToDictionary(s => s.Id, s => new ProcessingGap(s.ProcessingStartsAfterMinutes, s.ProcessingMinutes));
        var staffIds = await BookableStaffAsync(null, cancellationToken).ConfigureAwait(false);
        var offered = new Dictionary<Guid, IReadOnlyDictionary<Guid, ServiceOffering>>();
        foreach (var serviceId in serviceIds)
        {
            offered[serviceId] = await offerings.ResolveAsync(serviceId, staffIds, cancellationToken).ConfigureAwait(false);
        }

        // Who may do each part: the person named, if they are bookable and offer it, or everybody who offers it.
        var candidates = parts
            .Select(p => p.StaffMemberId is { } named
                ? staffIds.Where(id => id == named && offered[p.ServiceId][id].Offers).ToList()
                : staffIds.Where(id => offered[p.ServiceId][id].Offers).ToList())
            .ToList();
        if (candidates.Any(c => c.Count == 0))
        {
            return [];
        }

        var (inputs, now, recovery) = await InputsAsync(staffIds, zone, settings, fromDate, toDate, null, _ => null, gapsBookable, cancellationToken).ConfigureAwait(false);
        var byId = inputs.ToDictionary(i => i.StaffMemberId);

        // Where the visit may begin: every start the engine offers for the first part with any of its people, so the
        // notice, the booking horizon and the step of the clock are the engine's own.
        var first = parts[0];
        var firstGap = gapsBookable ? gaps[first.ServiceId] : ProcessingGap.None;
        var firstRequest = new AvailabilityRequest(
            zone,
            fromDate,
            toDate,
            offered[first.ServiceId][candidates[0][0]].Duration,
            recovery.For(first.ServiceId),
            settings.SlotStepMinutes,
            now,
            Notice(audience, settings),
            AdvanceDays(audience, settings),
            [.. candidates[0].Select(id => byId[id] with { ServiceDuration = offered[first.ServiceId][id].Duration })],
            firstGap);
        var starts = AvailabilityCalculator.Slots(firstRequest)
            .Select(s => s.Start)
            .Distinct()
            .OrderBy(s => s)
            .ToList();

        // People with a quieter day first, as the engine does for "anyone", then the salon's own order.
        var busyOn = new Dictionary<(Guid, LocalDate), int>();
        foreach (var input in inputs)
        {
            foreach (var busy in input.Busy)
            {
                var key = (input.StaffMemberId, busy.Start.InZone(zone).Date);
                busyOn[key] = busyOn.GetValueOrDefault(key) + 1;
            }
        }

        var plain = Plan(starts, null);
        if (rule == SlotRule.Grid || !settings.TidyStartTimes || await ShortestServiceAsync(cancellationToken).ConfigureAwait(false) is not { } shortest)
        {
            return plain;
        }

        // Start times that suit the diary (ADR 0111): the openings of the first part's people join the grid, and an
        // assignment that leaves any person a sliver is passed over for the next one.
        var openings = firstRequest.Staff.SelectMany(person => TidyStarts.FlushStarts(firstRequest, person));
        var tidy = Plan([.. starts.Concat(openings).Distinct().Order()], shortest);
        var client = TidyStarts.FallBackByDay(zone, tidy, plain, s => s.Start);
        return rule == SlotRule.Client ? client : Either(client, plain, s => s.Start);

        // Every start in the list that can be filled, with who does each part. With a shortest service the rule of ADR
        // 0111 applies to each person the visit uses.
        List<VisitSlot> Plan(IReadOnlyList<Instant> tried, Duration? sliver)
        {
            var plan = new List<VisitSlot>();
            foreach (var start in tried)
            {
                var day = start.InZone(zone).Date;
                IEnumerable<Guid> Quietest(IEnumerable<Guid> people) => people.OrderBy(id => busyOn.GetValueOrDefault((id, day))).ThenBy(staffIds.IndexOf);
                // One person for the whole visit first, where the parts left open allow it: no change of hands.
                var whole = Quietest(candidates.Skip(1).Aggregate(candidates[0].AsEnumerable(), (all, next) => all.Intersect(next))).Select(person =>
                {
                    var cursor = start;
                    foreach (var part in parts)
                    {
                        var length = offered[part.ServiceId][person].Duration;
                        if (!AvailabilityCalculator.IsFree(zone, byId[person], cursor, length, recovery.For(part.ServiceId), gapsBookable ? gaps[part.ServiceId] : ProcessingGap.None))
                        {
                            return ((Guid Person, Instant End)?)null;
                        }

                        cursor = cursor.Plus(length);
                    }

                    // The whole visit is one stretch of this person's day, with its longest recovery time after it.
                    if (sliver is { } least && TidyStarts.LeavesSliver(zone, byId[person], [new Interval(start, cursor.Plus(recovery.ForVisit(parts.Select(p => p.ServiceId))))], least))
                    {
                        return null;
                    }

                    return (person, cursor);
                }).FirstOrDefault(found => found is not null);
                if (whole is { } alone)
                {
                    plan.Add(new VisitSlot(start, alone.End, [.. parts.Select(_ => alone.Person)]));
                    continue;
                }

                var chosen = new Guid[parts.Count];
                var partStarts = new Instant[parts.Count];
                if (Assign(0, start, null) is { } end)
                {
                    plan.Add(new VisitSlot(start, end, [.. chosen]));
                }

                // Depth first over the parts: the person of the part before is tried first, so a visit changes hands only
                // where it has to. Returns the end of the visit, or null when this start cannot be filled.
                Instant? Assign(int index, Instant from, Guid? before)
                {
                    if (index == parts.Count)
                    {
                        return sliver is { } least && LeavesAnySliver(least) ? null : from;
                    }

                    var people = Quietest(candidates[index]);
                    foreach (var person in before is { } same && candidates[index].Contains(same) ? people.OrderByDescending(id => id == same) : people)
                    {
                        var length = offered[parts[index].ServiceId][person].Duration;
                        // The recovery time after a part is the person's own time before their next client; the visit itself goes on.
                        if (!AvailabilityCalculator.IsFree(zone, byId[person], from, length, recovery.For(parts[index].ServiceId), gapsBookable ? gaps[parts[index].ServiceId] : ProcessingGap.None))
                        {
                            continue;
                        }

                        chosen[index] = person;
                        partStarts[index] = from;
                        if (Assign(index + 1, from.Plus(length), person) is { } done)
                        {
                            return done;
                        }
                    }

                    return null;
                }

                // Each person's own parts of this visit, each with its recovery time after it, judged against their own day.
                bool LeavesAnySliver(Duration least)
                    => chosen.Distinct().Any(person => TidyStarts.LeavesSliver(
                        zone,
                        byId[person],
                        [.. Enumerable.Range(0, parts.Count).Where(i => chosen[i] == person).Select(i => new Interval(partStarts[i], partStarts[i].Plus(offered[parts[i].ServiceId][person].Duration).Plus(recovery.For(parts[i].ServiceId))))],
                        least));
            }

            return plan;
        }
    }

    public async Task<bool> CanHoldAsync(Guid staffMemberId, Instant start, Duration duration, ProcessingGap gap, Guid excludeAppointmentId, GapAudience audience, CancellationToken cancellationToken = default)
    {
        var zone = await TenantZone.ResolveAsync(tenantContext, tenantLookup, cancellationToken).ConfigureAwait(false);
        var settings = await settingService.LoadAsync<BookingSettings>(cancellationToken).ConfigureAwait(false);
        var gapsBookable = GapsBookable(audience, settings);
        var day = start.InZone(zone).Date;
        var (staff, _, recovery) = await InputsAsync([staffMemberId], zone, settings, day, day, excludeAppointmentId, _ => null, gapsBookable, cancellationToken).ConfigureAwait(false);
        // The time kept after the visit is its own service's (ADR 0136), as it is in every list of times.
        var serviceId = await db.Appointments.AsNoTracking().Where(a => a.Id == excludeAppointmentId).Select(a => a.ServiceId).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        var buffer = recovery.For(serviceId);

        // As for a slot: where this caller may not book into gaps, the visit's own gap is not free time either.
        return AvailabilityCalculator.IsFree(zone, staff[0], start, duration, buffer, gapsBookable ? gap : ProcessingGap.None);
    }

    private async Task<IReadOnlyList<Slot>> SlotsAsync(IReadOnlyList<Guid> serviceIds, Guid? staffMemberId, LocalDate fromDate, LocalDate toDate, Guid? excludeAppointmentId, SlotRule rule, GapAudience audience, CancellationToken cancellationToken)
    {
        if (toDate < fromDate)
        {
            throw new ArgumentException("The date range ends before it starts.", nameof(toDate));
        }

        var zone = await TenantZone.ResolveAsync(tenantContext, tenantLookup, cancellationToken).ConfigureAwait(false);
        // ADR 0167: the desk still moves a visit whose service has been retired since; the visit itself says what has to fit.
        var retired = audience == GapAudience.Desk && excludeAppointmentId is { } visitId
            ? await RetiredVisitAsync(visitId, serviceIds, cancellationToken).ConfigureAwait(false)
            : null;
        var listed = await db.Services.AsNoTracking().Where(s => serviceIds.Contains(s.Id) && (s.IsActive || retired != null))
            .Select(s => new { s.Id, s.Duration, s.ProcessingMinutes, s.ProcessingStartsAfterMinutes })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        if (serviceIds.FirstOrDefault(id => listed.All(d => d.Id != id)) is { } missing && missing != Guid.Empty)
        {
            throw new NoLongerBookableException($"Service {missing} does not exist or is not active in this salon.");
        }

        // One service after another without a gap: the visit is as long as its services together.
        var listDuration = retired?.Duration ?? listed.Aggregate(Duration.Zero, (sum, d) => sum + d.Duration);
        var settings = await settingService.LoadAsync<BookingSettings>(cancellationToken).ConfigureAwait(false);

        if (WithinReach(audience, settings, zone, fromDate, toDate) is not { } reach)
        {
            return [];
        }

        toDate = reach;

        // ADR 0135: the processing gap of the service being offered. Only for a visit of one service — a visit of
        // several is one stretch of the person's day, and its own gap is not modelled across the change of service, so
        // such a visit stays one block and can still be booked into another visit's gap.
        var gapsBookable = GapsBookable(audience, settings);
        var gap = retired is not null ? retired.Gap : serviceIds.Count == 1 && gapsBookable
            ? new ProcessingGap(listed.Single(d => d.Id == serviceIds[0]).ProcessingStartsAfterMinutes, listed.Single(d => d.Id == serviceIds[0]).ProcessingMinutes)
            : ProcessingGap.None;

        var staffIds = await BookableStaffAsync(staffMemberId, cancellationToken).ConfigureAwait(false);
        // Staff-specific durations; people who do not offer a service drop out here, also under "any staff" (ADR 0018).
        // Here one person does the whole visit, so they have to offer every one of its services (ADR 0095).
        var ownDuration = staffIds.ToDictionary(id => id, _ => Duration.Zero);
        foreach (var serviceId in serviceIds)
        {
            var offered = await offerings.ResolveAsync(serviceId, staffIds, cancellationToken).ConfigureAwait(false);
            staffIds = staffIds.Where(id => offered[id].Offers).ToList();
            foreach (var id in staffIds)
            {
                ownDuration[id] += retired?.Duration ?? offered[id].Duration;
            }
        }

        if (staffIds.Count == 0)
        {
            return [];
        }

        var (staff, now, recovery) = await InputsAsync(staffIds, zone, settings, fromDate, toDate, excludeAppointmentId, id => ownDuration[id], gapsBookable, cancellationToken).ConfigureAwait(false);
        var request = new AvailabilityRequest(
            zone,
            fromDate,
            toDate,
            listDuration,
            recovery.ForVisit(serviceIds),
            settings.SlotStepMinutes,
            now,
            Notice(audience, settings),
            AdvanceDays(audience, settings),
            staff,
            gap);

        var plain = staffMemberId is null ? AvailabilityCalculator.ForAnyStaff(request) : AvailabilityCalculator.Slots(request);
        if (rule == SlotRule.Grid || !settings.TidyStartTimes || await ShortestServiceAsync(cancellationToken).ConfigureAwait(false) is not { } shortest)
        {
            return plain;
        }

        var client = staffMemberId is null ? TidyStarts.ForAnyStaff(request, shortest) : TidyStarts.Slots(request, shortest);
        return rule == SlotRule.Client ? client : Either(client, plain, s => s.Start);
    }

    /// <summary>The visit's own length and gap when its service, the only one asked for, is retired; null for any other visit.</summary>
    private async Task<RetiredVisit?> RetiredVisitAsync(Guid appointmentId, IReadOnlyList<Guid> serviceIds, CancellationToken cancellationToken)
    {
        var serviceId = serviceIds[0];
        var visit = serviceIds.Count > 1
            ? null
            : await db.Appointments.AsNoTracking()
                .Where(a => a.Id == appointmentId && a.ServiceId == serviceId && db.Services.Any(s => s.Id == serviceId && !s.IsActive))
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);
        return visit is null ? null : new RetiredVisit(Duration.FromMinutes(visit.DurationMinutes), ProcessingGap.Of(visit));
    }

    private sealed record RetiredVisit(Duration Duration, ProcessingGap Gap);

    /// <summary>
    /// Whether a visit's processing gap counts as free for this call (ADR 0135). The desk and the diary always may —
    /// reception can see the gap and drop a booking into it — and the client's own pages only when the salon has
    /// switched <see cref="BookingSettings.OnlineBookingInGaps"/> on, which it is not by default.
    /// </summary>
    private static bool GapsBookable(GapAudience audience, BookingSettings settings)
        => audience == GapAudience.Desk || settings.OnlineBookingInGaps;

    /// <summary>
    /// How soon a visit may start (ADR 0160): the salon's notice is for clients booking online. The desk has the client in
    /// front of it, so only a time that has already begun is out.
    /// </summary>
    private static Duration Notice(GapAudience audience, BookingSettings settings)
        => audience == GapAudience.Desk ? Duration.Zero : Duration.FromMinutes(settings.MinNoticeMinutes);

    /// <summary>How many days ahead a visit may be (ADR 0171): the salon's own number is for clients booking online, the desk has a year.</summary>
    private static int AdvanceDays(GapAudience audience, BookingSettings settings)
        => audience == GapAudience.Desk ? BookingSettings.DeskAdvanceDays : settings.OnlineAdvanceDays();

    /// <summary>The last day asked for that can be booked at all; null when the whole range is too far ahead, and nothing needs to be read.</summary>
    private LocalDate? WithinReach(GapAudience audience, BookingSettings settings, DateTimeZone zone, LocalDate fromDate, LocalDate toDate)
    {
        var lastDay = clock.GetCurrentInstant().InZone(zone).Date.PlusDays(AdvanceDays(audience, settings));
        return fromDate > lastDay ? null : LocalDate.Min(toDate, lastDay);
    }

    /// <summary>
    /// What one booked visit takes of its staff member's day (ADR 0135): its active parts when this caller may book
    /// into a gap, and the whole visit otherwise, exactly as before ADR 0135.
    /// </summary>
    private static IReadOnlyList<Interval> StaffTime(Instant start, Instant end, Instant? gapStart, Instant? gapEnd, Duration buffer, bool gapsBookable)
    {
        var taken = end.Plus(buffer);
        return gapsBookable ? AppointmentGapRules.StaffTime(start, taken, gapStart, gapEnd) : [new Interval(start, taken)];
    }

    /// <summary>The salon's shortest active service, by its own length (ADR 0111); null when there is none to measure by.</summary>
    private async Task<Duration?> ShortestServiceAsync(CancellationToken cancellationToken)
    {
        var lengths = await db.Services.AsNoTracking().Where(s => s.IsActive).Select(s => s.Duration).ToListAsync(cancellationToken).ConfigureAwait(false);
        return lengths.Where(l => l > Duration.Zero).Select(l => (Duration?)l).Min();
    }

    /// <summary>
    /// What a client may have been offered (ADR 0111): every start of <paramref name="client"/>, and the starts of
    /// <paramref name="plain"/> it does not have, by start. A start in both keeps the client's person.
    /// </summary>
    private static List<T> Either<T>(IReadOnlyList<T> client, IReadOnlyList<T> plain, Func<T, Instant> startOf)
    {
        var offered = client.Select(startOf).ToHashSet();
        return [.. client.Concat(plain.Where(p => !offered.Contains(startOf(p)))).OrderBy(startOf)];
    }

    /// <summary>The active, bookable people in the salon's order; one of them when a person is named.</summary>
    private async Task<List<Guid>> BookableStaffAsync(Guid? staffMemberId, CancellationToken cancellationToken)
        => await db.StaffMembers.AsNoTracking()
            .Where(s => s.IsActive && s.IsBookable && (staffMemberId == null || s.Id == staffMemberId))
            .OrderBy(s => s.SortOrder).ThenBy(s => s.DisplayName).ThenBy(s => s.Id)
            .Select(s => s.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

    /// <summary>What the engine needs to know about each person in the window: when they work and when they are busy.</summary>
    private async Task<(StaffAvailabilityInput[] Staff, Instant Now, Recovery Recovery)> InputsAsync(
        List<Guid> staffIds,
        DateTimeZone zone,
        BookingSettings settings,
        LocalDate fromDate,
        LocalDate toDate,
        Guid? excludeAppointmentId,
        Func<Guid, Duration?> ownDuration,
        bool gapsBookable,
        CancellationToken cancellationToken)
    {
        var hours = await db.WorkingHours.AsNoTracking()
            .Where(w => staffIds.Contains(w.StaffMemberId))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        // Every service the salon has had, retired ones too: a visit booked before a service was retired keeps its time.
        var ownRecovery = await db.Services.AsNoTracking()
            .Select(s => new { s.Id, s.BufferAfterMinutes })
            .ToDictionaryAsync(s => s.Id, s => s.BufferAfterMinutes, cancellationToken)
            .ConfigureAwait(false);
        var recovery = new Recovery(settings.BufferAfterMinutes, ownRecovery);
        var windowStart = zone.AtStartOfDay(fromDate).ToInstant();
        var windowEnd = zone.AtStartOfDay(toDate.PlusDays(1)).ToInstant();
        // An appointment that ends just before the window still blocks its recovery time inside it, which is never longer
        // than the longest a service may have or the salon's own.
        var busyFrom = windowStart.Minus(Duration.FromMinutes(Math.Max(settings.BufferAfterMinutes, ServiceRules.MaxBufferAfterMinutes)));
        var active = AppointmentStateMachine.Active.ToArray();
        var appointments = await db.Appointments.AsNoTracking()
            .Where(a => staffIds.Contains(a.StaffMemberId) && active.Contains(a.Status) && a.Start < windowEnd && a.End > busyFrom && (excludeAppointmentId == null || a.Id != excludeAppointmentId))
            .Select(a => new { a.StaffMemberId, a.ServiceId, a.Start, a.End, a.GapStart, a.GapEnd })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        // Time off (ADR 0015) is busy time like an appointment: every entry whose local date span touches the window, one
        // interval per day in the salon's zone. The pure calculator excludes busy intervals, so nothing else changes.
        var timeOff = await db.StaffTimeOff.AsNoTracking()
            .Where(t => staffIds.Contains(t.StaffMemberId) && t.FromDate <= toDate && t.ToDate >= fromDate)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        // A freed time kept for a waiting client (ADR 0065) is busy for everybody else until the hold runs out or ends.
        var now = clock.GetCurrentInstant();
        var held = await db.WaitlistOffers.AsNoTracking()
            .Where(o => staffIds.Contains(o.StaffMemberId) && o.EndedAt == null && o.HeldUntil > now && o.Start < windowEnd && o.End > busyFrom)
            .Select(o => new { o.StaffMemberId, o.ServiceId, o.Start, o.End })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var staff = staffIds
            .Select(id => new StaffAvailabilityInput(
                id,
                hours.Where(h => h.StaffMemberId == id)
                    .GroupBy(h => h.Day)
                    .ToDictionary(g => g.Key, g => (IReadOnlyList<TimeRange>)g.Select(h => h.Range).OrderBy(r => r.Start).ToArray()),
                appointments.Where(a => a.StaffMemberId == id).SelectMany(a => StaffTime(a.Start, a.End, a.GapStart, a.GapEnd, recovery.For(a.ServiceId), gapsBookable))
                    .Concat(timeOff.Where(t => t.StaffMemberId == id).SelectMany(t => StaffTimeOffRules.ToIntervals(t, zone)))
                    // A hold keeps the whole freed stretch (ADR 0065): the visit that freed it is gone, so no gap is
                    // left in it for anybody else to book into.
                    .Concat(held.Where(h => h.StaffMemberId == id).Select(h => new Interval(h.Start, h.End.Plus(recovery.For(h.ServiceId)))))
                    .ToArray(),
                ownDuration(id)))
            .ToArray();
        return (staff, now, recovery);
    }

    /// <summary>
    /// The time a person keeps free after each visit (ADR 0136): the longer of the salon's buffer and the visit's own
    /// service's recovery time, by <see cref="ServiceRules.RecoveryMinutes"/>.
    /// </summary>
    private sealed class Recovery(int salonMinutes, IReadOnlyDictionary<Guid, int> serviceMinutes)
    {
        /// <summary>After one visit or part of a visit, by its service; a service not found keeps the salon's buffer.</summary>
        public Duration For(Guid serviceId)
            => Duration.FromMinutes(ServiceRules.RecoveryMinutes(salonMinutes, serviceMinutes.GetValueOrDefault(serviceId)));

        /// <summary>After a visit of several services one person does in one go: the longest of its services' times.</summary>
        public Duration ForVisit(IEnumerable<Guid> serviceIds) => serviceIds.Select(For).DefaultIfEmpty(For(Guid.Empty)).Max();
    }
}