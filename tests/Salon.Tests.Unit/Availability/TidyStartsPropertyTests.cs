using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;
using NodaTime;
using Salon.Core.Staff;
using Salon.Services.Availability;
using Interval = NodaTime.Interval;

namespace Salon.Tests.Unit.Availability;

/// <summary>
/// The promises of start times that suit the diary (ADR 0111) over random rotas, busy blocks, steps, buffers, notice and
/// both salon zones: every start offered is free and fits; none leaves a free stretch shorter than the shortest service
/// unless its day fell back to the plain grid; a day with times on the grid never ends up empty; only slivers are
/// hidden; and the moment a person's time opens up is offered when it leaves no sliver. Working ranges stay between
/// 05:00 and 23:00, as in <see cref="AvailabilityCalculatorPropertyTests"/>.
/// </summary>
public class TidyStartsPropertyTests
{
    private static readonly DateTimeZone[] Zones = [DateTimeZoneProviders.Tzdb["Europe/London"], DateTimeZoneProviders.Tzdb["Europe/Warsaw"]];

    private static readonly Gen<DateTimeZone> ZoneGen = Gen.Elements(Zones);

    private static readonly Gen<LocalDate> DateGen = Gen.OneOf(
        Gen.Choose(0, 20).Select(d => new LocalDate(2026, 3, 20).PlusDays(d)),
        Gen.Choose(0, 20).Select(d => new LocalDate(2026, 10, 15).PlusDays(d)),
        Gen.Choose(0, 13).Select(d => new LocalDate(2026, 6, 1).PlusDays(d)));

    private static readonly Gen<TimeRange> RangeGen =
        from start in Gen.Choose(5 * 12, (23 * 12) - 6)
        from length in Gen.Choose(6, (23 * 12) - start)
        select new TimeRange(LocalTime.Midnight.PlusMinutes(start * 5), LocalTime.Midnight.PlusMinutes((start + length) * 5));

    private static readonly Gen<IReadOnlyDictionary<IsoDayOfWeek, IReadOnlyList<TimeRange>>> RotaGen =
        Gen.ArrayOf(Gen.Zip(Gen.Elements(WorkingHoursRules.Week.ToArray()), Gen.ArrayOf(RangeGen).Select(NonOverlapping)))
            .Select(pairs => (IReadOnlyDictionary<IsoDayOfWeek, IReadOnlyList<TimeRange>>)pairs
                .Where(p => p.Item2.Count > 0)
                .GroupBy(p => p.Item1)
                .ToDictionary(g => g.Key, g => g.First().Item2));

    private static readonly Gen<Duration> ShortestGen = Gen.Elements(5, 10, 15, 20, 30, 45, 60).Select(m => Duration.FromMinutes(m));

    [Property(MaxTest = 200)]
    public Property Every_offered_start_is_free_fits_and_keeps_the_booking_rules()
    {
        return Prop.ForAll(InputGen().ToArbitrary(), input =>
        {
            var (request, shortest) = input;
            var earliest = request.Now.Plus(request.MinNotice);
            var lastDay = request.Now.InZone(request.Zone).Date.PlusDays(request.MaxAdvanceDays);
            return TidyStarts.Slots(request, shortest).All(slot =>
            {
                var staff = StaffOf(request, slot);
                var day = slot.Start.InZone(request.Zone).Date;
                return slot.End - slot.Start == (staff.ServiceDuration ?? request.ServiceDuration)
                    && AvailabilityCalculator.IsFree(request.Zone, staff, slot.Start, slot.End - slot.Start, request.Buffer, request.Gap)
                    && slot.Start >= earliest
                    && day >= request.From && day <= request.To && day <= lastDay;
            });
        });
    }

    [Property(MaxTest = 200)]
    public Property No_offered_start_leaves_a_sliver_unless_its_day_fell_back_to_the_grid()
    {
        return Prop.ForAll(InputGen().ToArbitrary(), input =>
        {
            var (request, shortest) = input;
            var plainByDay = AvailabilityCalculator.Slots(request).ToLookup(s => s.Start.InZone(request.Zone).Date);
            return TidyStarts.Slots(request, shortest)
                .GroupBy(s => s.Start.InZone(request.Zone).Date)
                .All(day => day.All(slot => !LeavesSliver(request, slot, shortest)) || day.SequenceEqual(plainByDay[day.Key]));
        });
    }

    [Property(MaxTest = 200)]
    public Property A_day_with_times_on_the_grid_always_has_times()
    {
        return Prop.ForAll(InputGen().ToArbitrary(), input =>
        {
            var (request, shortest) = input;
            var tidyDays = TidyStarts.Slots(request, shortest).Select(s => s.Start.InZone(request.Zone).Date).ToHashSet();
            var anyDays = TidyStarts.ForAnyStaff(request, shortest).Select(s => s.Start.InZone(request.Zone).Date).ToHashSet();
            var plainDays = AvailabilityCalculator.Slots(request).Select(s => s.Start.InZone(request.Zone).Date).ToHashSet();
            return plainDays.IsSubsetOf(tidyDays) && plainDays.IsSubsetOf(anyDays);
        });
    }

    [Property(MaxTest = 200)]
    public Property Only_slivers_are_hidden_and_every_opening_that_leaves_none_is_offered()
    {
        return Prop.ForAll(InputGen().ToArbitrary(), input =>
        {
            var (request, shortest) = input;
            var offered = TidyStarts.Slots(request, shortest).Select(s => (s.StaffMemberId, s.Start)).ToHashSet();
            var gridKept = AvailabilityCalculator.Slots(request)
                .Where(s => !LeavesSliver(request, s, shortest))
                .All(s => offered.Contains((s.StaffMemberId, s.Start)));
            var openingsKept = request.Staff.All(staff =>
            {
                var length = (staff.ServiceDuration ?? request.ServiceDuration) + request.Buffer;
                return TidyStarts.FlushStarts(request, staff)
                    .Where(start => !TidyStarts.LeavesSliver(request.Zone, staff, [new Interval(start, start + length)], shortest))
                    .All(start => offered.Contains((staff.StaffMemberId, start)));
            });
            return gridKept && openingsKept;
        });
    }

    [Property(MaxTest = 200)]
    public Property Anyone_gets_one_person_per_start_in_order_from_what_each_person_is_offered()
    {
        return Prop.ForAll(InputGen().ToArbitrary(), input =>
        {
            var (request, shortest) = input;
            var any = TidyStarts.ForAnyStaff(request, shortest);
            var perStaff = TidyStarts.Slots(request, shortest).Concat(AvailabilityCalculator.Slots(request)).ToHashSet();
            var oneEach = any.Select(s => s.Start).Distinct().Count() == any.Count;
            var ordered = any.Zip(any.Skip(1)).All(pair => pair.First.Start < pair.Second.Start);
            return oneEach && ordered && any.All(perStaff.Contains);
        });
    }

    [Property(MaxTest = 100)]
    public Property The_rule_is_deterministic()
    {
        return Prop.ForAll(InputGen().ToArbitrary(), input =>
            TidyStarts.Slots(input.Request, input.Shortest).SequenceEqual(TidyStarts.Slots(input.Request, input.Shortest))
            && TidyStarts.ForAnyStaff(input.Request, input.Shortest).SequenceEqual(TidyStarts.ForAnyStaff(input.Request, input.Shortest)));
    }

    private static bool LeavesSliver(AvailabilityRequest request, Slot slot, Duration shortest)
        => TidyStarts.LeavesSliver(request.Zone, StaffOf(request, slot), [new Interval(slot.Start, slot.End.Plus(request.Buffer))], shortest);

    private static StaffAvailabilityInput StaffOf(AvailabilityRequest request, Slot slot) => request.Staff.Single(s => s.StaffMemberId == slot.StaffMemberId);

    private static Gen<(AvailabilityRequest Request, Duration Shortest)> InputGen()
        => from request in RequestGen()
           from shortest in ShortestGen
           select (request, shortest);

    private static Gen<AvailabilityRequest> RequestGen()
        => from zone in ZoneGen
           from firstDay in DateGen
           from days in Gen.Choose(0, 6)
           from serviceMinutes in Gen.Elements(15, 20, 30, 45, 60, 90)
           from bufferMinutes in Gen.Elements(0, 0, 5, 10, 15)
           from step in Gen.Elements(5, 10, 15, 20, 30, 60)
           from nowOffsetHours in Gen.Choose(-72, 72)
           from noticeMinutes in Gen.Elements(0, 30, 60, 120)
           from maxAdvance in Gen.Elements(1, 3, 7, 60)
           from staffCount in Gen.Choose(0, 3)
           from staff in Gen.ArrayOf(StaffGen(zone, firstDay, firstDay.PlusDays(days)), staffCount)
           from overrides in Gen.ArrayOf(Gen.OneOf(Gen.Constant((Duration?)null), Gen.Elements(20, 40, 75).Select(m => (Duration?)Duration.FromMinutes(m))), staffCount)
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
               staff.Select((s, i) => s with { StaffMemberId = Guid.Parse($"00000000-0000-0000-0000-{i + 1:D12}"), ServiceDuration = overrides[i] }).ToArray());

    private static Gen<StaffAvailabilityInput> StaffGen(DateTimeZone zone, LocalDate firstDay, LocalDate lastDay)
        => from rota in RotaGen
           from busyCount in Gen.Choose(0, 5)
           from busy in Gen.ArrayOf(BusyGen(zone, firstDay, lastDay), busyCount)
           select new StaffAvailabilityInput(Guid.Empty, rota, busy);

    /// <summary>A busy block of 5 minutes to 3 hours starting on the 5-minute grid somewhere in the requested days.</summary>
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
}