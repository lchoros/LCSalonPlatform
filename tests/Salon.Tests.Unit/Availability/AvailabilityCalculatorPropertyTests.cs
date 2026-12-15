using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;
using NodaTime;
using Salon.Core.Staff;
using Salon.Services.Availability;
using Interval = NodaTime.Interval;

namespace Salon.Tests.Unit.Availability;

/// <summary>
/// The invariants ADR 0012 demands of the engine, over random rotas, busy intervals, steps, buffers and both salon zones.
/// Working ranges stay between 05:00 and 23:00 so a range never spans the night-time DST change (that edge is covered by
/// the example tests); the dates themselves include both 2026 DST change weekends.
/// </summary>
public class AvailabilityCalculatorPropertyTests
{
    private static readonly DateTimeZone[] Zones = [DateTimeZoneProviders.Tzdb["Europe/London"], DateTimeZoneProviders.Tzdb["Europe/Warsaw"]];

    /// <summary>Clock steps that divide the hour, as a salon would configure.</summary>
    private static readonly Gen<int> StepGen = Gen.Elements(5, 10, 15, 20, 30, 60);

    private static readonly Gen<DateTimeZone> ZoneGen = Gen.Elements(Zones);

    /// <summary>Six weeks around each 2026 DST change plus a plain summer fortnight.</summary>
    private static readonly Gen<LocalDate> DateGen = Gen.OneOf(
        Gen.Choose(0, 20).Select(d => new LocalDate(2026, 3, 20).PlusDays(d)),
        Gen.Choose(0, 20).Select(d => new LocalDate(2026, 10, 15).PlusDays(d)),
        Gen.Choose(0, 13).Select(d => new LocalDate(2026, 6, 1).PlusDays(d)));

    /// <summary>A working range on the 5-minute grid between 05:00 and 23:00, at least 30 minutes long.</summary>
    private static readonly Gen<TimeRange> RangeGen =
        from start in Gen.Choose(5 * 12, (23 * 12) - 6)
        from length in Gen.Choose(6, (23 * 12) - start)
        select new TimeRange(LocalTime.Midnight.PlusMinutes(start * 5), LocalTime.Midnight.PlusMinutes((start + length) * 5));

    /// <summary>Up to two non-overlapping ranges per day (ADR 0010), for a random subset of the week.</summary>
    private static readonly Gen<IReadOnlyDictionary<IsoDayOfWeek, IReadOnlyList<TimeRange>>> RotaGen =
        Gen.ArrayOf(Gen.Zip(Gen.Elements(WorkingHoursRules.Week.ToArray()), Gen.ArrayOf(RangeGen).Select(NonOverlapping)))
            .Select(pairs => (IReadOnlyDictionary<IsoDayOfWeek, IReadOnlyList<TimeRange>>)pairs
                .Where(p => p.Item2.Count > 0)
                .GroupBy(p => p.Item1)
                .ToDictionary(g => g.Key, g => g.First().Item2));

    [Property(MaxTest = 200)]
    public Property No_slot_overlaps_a_busy_interval_even_with_its_buffer()
    {
        return Prop.ForAll(RequestGen().ToArbitrary(), request =>
        {
            var busyByStaff = request.Staff.ToDictionary(s => s.StaffMemberId, s => s.Busy);
            return AvailabilityCalculator.Slots(request).All(slot =>
                busyByStaff[slot.StaffMemberId].All(busy => !Overlaps(busy, new Interval(slot.Start, slot.End.Plus(request.Buffer)))));
        });
    }

    [Property(MaxTest = 200)]
    public Property Every_slot_with_its_buffer_lies_inside_one_working_range_of_its_staff_member()
    {
        return Prop.ForAll(RequestGen().ToArbitrary(), request =>
        {
            var rotas = request.Staff.ToDictionary(s => s.StaffMemberId, s => s.WorkingRanges);
            return AvailabilityCalculator.Slots(request).All(slot =>
            {
                var start = slot.Start.InZone(request.Zone).LocalDateTime;
                var end = slot.End.Plus(request.Buffer).InZone(request.Zone).LocalDateTime;
                return start.Date >= request.From
                    && start.Date <= request.To
                    && rotas[slot.StaffMemberId].TryGetValue(start.DayOfWeek, out var ranges)
                    && ranges.Any(r => start.TimeOfDay >= r.Start && end.Date == start.Date && end.TimeOfDay <= r.End);
            });
        });
    }

    [Property(MaxTest = 200)]
    public Property Slots_start_on_the_clock_step_last_the_service_duration_and_are_ordered()
    {
        return Prop.ForAll(RequestGen().ToArbitrary(), request =>
        {
            var slots = AvailabilityCalculator.Slots(request);
            var aligned = slots.All(s =>
            {
                var local = s.Start.InZone(request.Zone).TimeOfDay;
                return local.Second == 0 && ((local.Hour * 60) + local.Minute) % request.StepMinutes == 0;
            });
            var duration = slots.All(s => s.End - s.Start == request.ServiceDuration);
            var ordered = slots.Zip(slots.Skip(1)).All(pair => pair.First.Start <= pair.Second.Start);
            var notice = slots.All(s => s.Start >= request.Now.Plus(request.MinNotice));
            return aligned && duration && ordered && notice;
        });
    }

    [Property(MaxTest = 200)]
    public Property Adding_a_busy_interval_never_adds_a_slot()
    {
        var gen =
            from request in RequestGen().Where(r => r.Staff.Count > 0)
            from index in Gen.Choose(0, request.Staff.Count - 1)
            from busy in BusyGen(request.Zone, request.From, request.To)
            select (Request: request, Index: index, Busy: busy);

        return Prop.ForAll(gen.ToArbitrary(), input =>
        {
            var before = AvailabilityCalculator.Slots(input.Request).ToHashSet();
            var staff = input.Request.Staff.ToList();
            staff[input.Index] = staff[input.Index] with { Busy = [.. staff[input.Index].Busy, input.Busy] };

            var after = AvailabilityCalculator.Slots(input.Request with { Staff = staff });

            return after.All(before.Contains);
        });
    }

    [Property(MaxTest = 200)]
    public Property Any_staff_is_the_union_of_per_staff_results_with_one_slot_per_start()
    {
        return Prop.ForAll(RequestGen().ToArbitrary(), request =>
        {
            var perStaff = request.Staff
                .SelectMany(s => AvailabilityCalculator.Slots(request with { Staff = [s] }))
                .ToHashSet();
            var any = AvailabilityCalculator.ForAnyStaff(request);

            var sameStarts = any.Select(s => s.Start).ToHashSet().SetEquals(perStaff.Select(s => s.Start));
            var oneEach = any.Select(s => s.Start).Distinct().Count() == any.Count;
            var fromPerStaff = any.All(perStaff.Contains);
            var ordered = any.Zip(any.Skip(1)).All(pair => pair.First.Start < pair.Second.Start);
            return sameStarts && oneEach && fromPerStaff && ordered;
        });
    }

    [Property(MaxTest = 100)]
    public Property The_engine_is_deterministic()
    {
        return Prop.ForAll(RequestGen().ToArbitrary(), request =>
            AvailabilityCalculator.Slots(request).SequenceEqual(AvailabilityCalculator.Slots(request)));
    }

    /// <summary>ADR 0018: a staff-specific duration replaces the service duration for that person's slots and nobody else's.</summary>
    [Property(MaxTest = 200)]
    public Property Every_slot_lasts_the_effective_duration_of_its_staff_member()
    {
        var gen =
            from request in RequestGen()
            from overrides in Gen.ArrayOf(Gen.OneOf(Gen.Constant((Duration?)null), Gen.Elements(10, 20, 30, 40, 50, 60, 75, 90, 120).Select(m => (Duration?)Duration.FromMinutes(m))), request.Staff.Count)
            select request with { Staff = request.Staff.Select((s, i) => s with { ServiceDuration = overrides[i] }).ToArray() };

        return Prop.ForAll(gen.ToArbitrary(), request =>
        {
            var effective = request.Staff.ToDictionary(s => s.StaffMemberId, s => s.ServiceDuration ?? request.ServiceDuration);
            var perStaff = AvailabilityCalculator.Slots(request);
            var any = AvailabilityCalculator.ForAnyStaff(request);
            return perStaff.All(s => s.End - s.Start == effective[s.StaffMemberId])
                && any.All(s => s.End - s.Start == effective[s.StaffMemberId])
                && perStaff.All(s => !request.Staff.Single(x => x.StaffMemberId == s.StaffMemberId).Busy.Any(b => Overlaps(b, new Interval(s.Start, s.End.Plus(request.Buffer)))));
        });
    }

    /// <summary>A processing window of a service (ADR 0135): where inside the service the gap starts and how long it is.
    /// Zero minutes is no processing time at all, so the visit is one solid block.</summary>
    private static readonly Gen<ProcessingGap> GapGen =
        from startsAfter in Gen.Elements(0, 5, 10, 15, 20, 30, 45, 60, 90, 120, 180)
        from minutes in Gen.Elements(0, 0, 5, 10, 15, 20, 30, 45, 60, 90)
        select new ProcessingGap(startsAfter, minutes);

    /// <summary>The same requests, some with a processing window on the service being offered.</summary>
    private static Gen<AvailabilityRequest> GapRequestGen() => from request in RequestGen() from gap in GapGen select request with { Gap = gap };

    /// <summary>
    /// ADR 0135: a candidate is tested part by part. Every part of the visit being offered — the time before the gap and
    /// the time after it, each with the buffer at the end of the visit — has to be clear, and the two parts are the
    /// person's own staff time, so no two of them ever overlap.
    /// </summary>
    [Property(MaxTest = 200)]
    public Property No_two_active_parts_of_one_person_overlap_in_the_slots_offered()
    {
        return Prop.ForAll(GapRequestGen().ToArbitrary(), request =>
        {
            var busyByStaff = request.Staff.ToDictionary(s => s.StaffMemberId, s => s.Busy);
            var lengthByStaff = request.Staff.ToDictionary(s => s.StaffMemberId, s => s.ServiceDuration ?? request.ServiceDuration);
            return AvailabilityCalculator.Slots(request).All(slot =>
            {
                var parts = PartsOf(slot.Start, lengthByStaff[slot.StaffMemberId], request.Buffer, request.Gap);
                var clear = parts.All(part => !busyByStaff[slot.StaffMemberId].Any(busy => Overlaps(busy, part)));
                var apart = parts.Zip(parts.Skip(1)).All(pair => pair.First.End <= pair.Second.Start);
                var inside = parts.All(part => part.Start >= slot.Start && part.End <= slot.End.Plus(request.Buffer));
                return clear && apart && inside;
            });
        });
    }

    /// <summary>
    /// The regression guard ADR 0135 asks for: with no processing gap anywhere — none on the service being offered and
    /// none inside the busy intervals — the engine offers exactly what it offered before the gap existed.
    /// </summary>
    [Property(MaxTest = 200)]
    public Property With_no_gap_anywhere_the_slots_are_exactly_the_solid_blocks()
    {
        return Prop.ForAll(GapRequestGen().ToArbitrary(), request =>
            AvailabilityCalculator.Slots(request with { Gap = ProcessingGap.None }).SequenceEqual(SolidBlocks(request)));
    }

    /// <summary>Opening the gap can only add times: a start that was free as one solid block is still free part by part.</summary>
    [Property(MaxTest = 200)]
    public Property Opening_the_gap_never_takes_a_slot_away()
    {
        return Prop.ForAll(GapRequestGen().ToArbitrary(), request =>
        {
            var solid = AvailabilityCalculator.Slots(request with { Gap = ProcessingGap.None }).ToHashSet();
            var parted = AvailabilityCalculator.Slots(request);
            return solid.All(parted.Contains);
        });
    }

    /// <summary>The part-by-part test the engine offers slots by is the same one <see cref="AvailabilityCalculator.IsFree"/> answers by.</summary>
    [Property(MaxTest = 200)]
    public Property IsFree_agrees_with_the_slots_part_by_part()
    {
        return Prop.ForAll(GapRequestGen().ToArbitrary(), request =>
        {
            var offered = AvailabilityCalculator.Slots(request).ToHashSet();
            var earliest = request.Now.Plus(request.MinNotice);
            var lastDay = request.Now.InZone(request.Zone).Date.PlusDays(request.MaxAdvanceDays);
            foreach (var staff in request.Staff)
            {
                var length = staff.ServiceDuration ?? request.ServiceDuration;
                for (var day = request.From; day <= request.To && day <= lastDay; day = day.PlusDays(1))
                {
                    if (!staff.WorkingRanges.TryGetValue(day.DayOfWeek, out var ranges))
                    {
                        continue;
                    }

                    foreach (var range in ranges)
                    {
                        var minuteOfDay = (range.Start.Hour * 60) + range.Start.Minute;
                        var aligned = range.Start.Second != 0 || minuteOfDay % request.StepMinutes != 0
                            ? ((minuteOfDay / request.StepMinutes) + 1) * request.StepMinutes
                            : minuteOfDay;
                        for (var start = day.AtMidnight().PlusMinutes(aligned); start.PlusTicks(length.Plus(request.Buffer).BclCompatibleTicks) <= day.At(range.End); start = start.PlusMinutes(request.StepMinutes))
                        {
                            var instant = request.Zone.AtLeniently(start).ToInstant();
                            if (instant < earliest)
                            {
                                continue;
                            }

                            var free = AvailabilityCalculator.IsFree(request.Zone, staff, instant, length, request.Buffer, request.Gap);
                            var onTheList = offered.Any(s => s.StaffMemberId == staff.StaffMemberId && s.Start == instant);
                            if (free != onTheList)
                            {
                                return false;
                            }
                        }
                    }
                }
            }

            return true;
        });
    }

    /// <summary>
    /// The other half of ADR 0135: a start the engine passes over must really be blocked. A start on the clock's step,
    /// inside a working range, after the notice and inside the horizon, whose every part is clear of the person's busy
    /// parts, is offered — the gap is not a reason to hide a time that is there.
    /// </summary>
    [Property(MaxTest = 200)]
    public Property Every_start_whose_parts_are_all_clear_is_offered()
    {
        return Prop.ForAll(GapRequestGen().ToArbitrary(), request =>
        {
            var offered = AvailabilityCalculator.Slots(request).ToHashSet();
            var earliest = request.Now.Plus(request.MinNotice);
            var lastDay = request.Now.InZone(request.Zone).Date.PlusDays(request.MaxAdvanceDays);
            foreach (var staff in request.Staff)
            {
                var length = staff.ServiceDuration ?? request.ServiceDuration;
                for (var day = request.From; day <= request.To && day <= lastDay; day = day.PlusDays(1))
                {
                    if (!staff.WorkingRanges.TryGetValue(day.DayOfWeek, out var ranges))
                    {
                        continue;
                    }

                    foreach (var range in ranges)
                    {
                        var minuteOfDay = (range.Start.Hour * 60) + range.Start.Minute;
                        var aligned = range.Start.Second != 0 || range.Start.NanosecondOfSecond != 0 || minuteOfDay % request.StepMinutes != 0
                            ? ((minuteOfDay / request.StepMinutes) + 1) * request.StepMinutes
                            : minuteOfDay;
                        for (var start = day.AtMidnight().PlusMinutes(aligned); start.PlusTicks(length.Plus(request.Buffer).BclCompatibleTicks) <= day.At(range.End); start = start.PlusMinutes(request.StepMinutes))
                        {
                            var instant = request.Zone.AtLeniently(start).ToInstant();
                            if (instant < earliest)
                            {
                                continue;
                            }

                            var clear = PartsOf(instant, length, request.Buffer, request.Gap)
                                .All(part => !staff.Busy.Any(busy => Overlaps(busy, part)));
                            if (clear && !offered.Any(s => s.StaffMemberId == staff.StaffMemberId && s.Start == instant))
                            {
                                return false;
                            }
                        }
                    }
                }
            }

            return true;
        });
    }

    /// <summary>
    /// The engine as ADR 0012 wrote it, before ADR 0135: one solid block per start, whole ranges and whole busy
    /// intervals. Written out here so the guard above compares against something the engine cannot quietly redefine.
    /// </summary>
    private static List<Slot> SolidBlocks(AvailabilityRequest request)
    {
        var slots = new List<Slot>();
        var earliest = request.Now.Plus(request.MinNotice);
        var lastDay = request.Now.InZone(request.Zone).Date.PlusDays(request.MaxAdvanceDays);
        foreach (var staff in request.Staff)
        {
            var length = staff.ServiceDuration ?? request.ServiceDuration;
            var occupied = length.Plus(request.Buffer).BclCompatibleTicks;
            var seen = new HashSet<Instant>();
            for (var day = request.From; day <= request.To && day <= lastDay; day = day.PlusDays(1))
            {
                if (!staff.WorkingRanges.TryGetValue(day.DayOfWeek, out var ranges))
                {
                    continue;
                }

                foreach (var range in ranges.OrderBy(r => r.Start))
                {
                    var minuteOfDay = (range.Start.Hour * 60) + range.Start.Minute;
                    var aligned = range.Start.Second != 0 || range.Start.NanosecondOfSecond != 0 || minuteOfDay % request.StepMinutes != 0
                        ? ((minuteOfDay / request.StepMinutes) + 1) * request.StepMinutes
                        : minuteOfDay;
                    for (var start = day.AtMidnight().PlusMinutes(aligned); start.PlusTicks(occupied) <= day.At(range.End); start = start.PlusMinutes(request.StepMinutes))
                    {
                        var instant = request.Zone.AtLeniently(start).ToInstant();
                        if (instant < earliest || !seen.Add(instant))
                        {
                            continue;
                        }

                        var end = instant.Plus(length);
                        var held = new Interval(instant, end.Plus(request.Buffer));
                        if (staff.Busy.Any(busy => Overlaps(busy, held)))
                        {
                            continue;
                        }

                        slots.Add(new Slot(staff.StaffMemberId, instant, end));
                    }
                }
            }
        }

        return [.. slots.OrderBy(s => s.Start).ThenBy(s => request.Staff.ToList().FindIndex(x => x.StaffMemberId == s.StaffMemberId))];
    }

    /// <summary>
    /// A visit's own staff time, worked out here from the service's processing fields rather than from the engine: the
    /// window fails closed when it does not fit the time the booking actually takes, so a person's own shorter duration
    /// (ADR 0018) leaves one solid block.
    /// </summary>
    private static List<Interval> PartsOf(Instant start, Duration length, Duration buffer, ProcessingGap gap)
    {
        var end = start.Plus(length).Plus(buffer);
        var window = Duration.FromMinutes(gap.StartsAfterMinutes + gap.Minutes);
        if (gap.Minutes <= 0 || gap.StartsAfterMinutes < 0 || window > length)
        {
            return [new Interval(start, end)];
        }

        var gapStart = start.Plus(Duration.FromMinutes(gap.StartsAfterMinutes));
        var gapEnd = gapStart.Plus(Duration.FromMinutes(gap.Minutes));
        var parts = new List<Interval>(2);
        if (gapStart > start)
        {
            parts.Add(new Interval(start, gapStart));
        }

        if (gapEnd < end)
        {
            parts.Add(new Interval(gapEnd, end));
        }

        return parts.Count == 0 ? [new Interval(start, end)] : parts;
    }

    private static Gen<AvailabilityRequest> RequestGen()
        => from zone in ZoneGen
           from firstDay in DateGen
           from days in Gen.Choose(0, 6)
           from serviceMinutes in Gen.Elements(15, 20, 30, 45, 60, 90)
           from bufferMinutes in Gen.Elements(0, 0, 5, 10, 15)
           from step in StepGen
           from nowOffsetHours in Gen.Choose(-72, 72)
           from noticeMinutes in Gen.Elements(0, 30, 60, 120)
           from maxAdvance in Gen.Elements(1, 3, 7, 60)
           from staffCount in Gen.Choose(0, 3)
           from staff in Gen.ArrayOf(StaffGen(zone, firstDay, firstDay.PlusDays(days)), staffCount)
           select new AvailabilityRequest(
               zone,
               firstDay,
               firstDay.PlusDays(days),
               Duration.FromMinutes(serviceMinutes),
               Duration.FromMinutes(bufferMinutes),
               step,
               zone.AtStartOfDay(firstDay).ToInstant().Plus(Duration.FromHours(nowOffsetHours)),
               Duration.FromMinutes(noticeMinutes),
               maxAdvance,
               staff.Select((s, i) => s with { StaffMemberId = Guid.Parse($"00000000-0000-0000-0000-{i + 1:D12}") }).ToArray());

    private static Gen<StaffAvailabilityInput> StaffGen(DateTimeZone zone, LocalDate firstDay, LocalDate lastDay)
        => from rota in RotaGen
           from busyCount in Gen.Choose(0, 4)
           from busy in Gen.ArrayOf(BusyGen(zone, firstDay, lastDay), busyCount)
           select new StaffAvailabilityInput(Guid.Empty, rota, busy);

    /// <summary>A busy interval of 5 minutes to 3 hours starting on the 5-minute grid somewhere in the requested days.</summary>
    private static Gen<Interval> BusyGen(DateTimeZone zone, LocalDate firstDay, LocalDate lastDay)
        => from dayOffset in Gen.Choose(0, Period.Between(firstDay, lastDay, PeriodUnits.Days).Days)
           from startMinute in Gen.Choose(0, (24 * 12) - 1)
           from length in Gen.Choose(1, 36)
           let start = zone.AtLeniently(firstDay.PlusDays(dayOffset).AtMidnight().PlusMinutes(startMinute * 5)).ToInstant()
           select new Interval(start, start.Plus(Duration.FromMinutes(length * 5)));

    private static IReadOnlyList<TimeRange> NonOverlapping(TimeRange[] ranges)
    {
        var kept = new List<TimeRange>();
        foreach (var range in ranges.OrderBy(r => r.Start))
        {
            if (kept.Count < WorkingHoursRules.MaxRangesPerDay && kept.All(k => !k.Overlaps(range)))
            {
                kept.Add(range);
            }
        }

        return kept;
    }

    private static bool Overlaps(Interval a, Interval b) => a.Start < b.End && b.Start < a.End;
}