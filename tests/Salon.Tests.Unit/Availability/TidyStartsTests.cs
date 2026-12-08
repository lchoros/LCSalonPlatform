using NodaTime;
using Salon.Core.Staff;
using Salon.Services.Availability;

namespace Salon.Tests.Unit.Availability;

/// <summary>
/// Worked examples for start times that suit the diary (ADR 0111): no start that leaves a free stretch shorter than the
/// salon's shortest service before or after it, the end of a busy block and the start of a working period offered even
/// off the step of the clock, and a day the rule would empty keeps the plain grid. A 30-minute service on a 15-minute
/// step, the shortest service 30 minutes, unless a test says otherwise.
/// </summary>
public class TidyStartsTests
{
    private static readonly DateTimeZone London = DateTimeZoneProviders.Tzdb["Europe/London"];
    private static readonly Guid Anna = Guid.Parse("0190a1b2-c3d4-7e5f-8a9b-000000000001");
    private static readonly Guid Tom = Guid.Parse("0190a1b2-c3d4-7e5f-8a9b-000000000002");

    /// <summary>A Monday in June 2026 (BST); "now" is the Sunday before at noon UTC, so notice and advance rules do not interfere.</summary>
    private static readonly LocalDate Monday = new(2026, 6, 15);
    private static readonly LocalDate Tuesday = Monday.PlusDays(1);
    private static readonly Instant SundayNoon = Instant.FromUtc(2026, 6, 14, 12, 0);
    private static readonly Duration HalfHour = Duration.FromMinutes(30);

    [Fact]
    public void A_start_that_leaves_a_sliver_before_it_is_not_offered()
    {
        var staff = Staff(Anna, NineToFive(), Busy(Monday, "09:00", "10:00"));

        var times = Times(TidyStarts.Slots(Request(staff), HalfHour));

        times.ShouldContain(T("10:00"), "flush against the visit before");
        times.ShouldNotContain(T("10:15"), "10:00–10:15 would be a quarter of an hour nobody can book");
        times.ShouldContain(T("10:30"), "half an hour before it is long enough for the shortest service");
    }

    [Fact]
    public void A_start_that_leaves_a_sliver_after_it_is_not_offered()
    {
        var staff = Staff(Anna, NineToFive(), Busy(Monday, "11:00", "12:00"));

        var times = Times(TidyStarts.Slots(Request(staff), HalfHour));

        times.ShouldContain(T("10:00"), "10:30–11:00 is long enough");
        times.ShouldNotContain(T("10:15"), "10:45–11:00 would be left");
        times.ShouldContain(T("10:30"), "flush against the visit after");
        times.ShouldContain(T("12:00"));
    }

    [Fact]
    public void The_end_of_a_busy_block_is_offered_even_off_the_grid()
    {
        var staff = Staff(Anna, NineToFive(), Busy(Monday, "09:00", "10:20"));

        var plain = Times(AvailabilityCalculator.Slots(Request(staff)));
        var times = Times(TidyStarts.Slots(Request(staff), HalfHour));

        plain.ShouldNotContain(T("10:20"), "the grid alone never offers it");
        times.ShouldContain(T("10:20"));
        times.ShouldNotContain(T("10:30"), "ten minutes left before it");
        times.ShouldNotContain(T("10:45"), "twenty-five minutes left before it");
        times.ShouldContain(T("11:00"), "forty minutes before it is enough");
        times.ShouldBeInOrder();
        times.Distinct().Count().ShouldBe(times.Count);
    }

    [Fact]
    public void The_edges_of_the_working_day_count_like_a_visit()
    {
        var staff = Staff(Anna, Day(IsoDayOfWeek.Monday, ("09:10", "17:00")));

        var times = Times(TidyStarts.Slots(Request(staff), HalfHour));

        times.First().ShouldBe(T("09:10"), "the start of the working period is offered off the grid");
        times.ShouldNotContain(T("09:15"));
        times.ShouldNotContain(T("09:30"), "twenty minutes after the day begins");
        times.ShouldContain(T("09:45"));
        times.ShouldNotContain(T("16:15"), "16:45–17:00 would be left at the end of the day");
        times.Last().ShouldBe(T("16:30"));
    }

    [Fact]
    public void The_new_visit_keeps_its_own_buffer_and_a_visit_before_counts_with_its_buffer()
    {
        // The busy block already holds the 10-minute buffer of the visit before (09:00–10:00 + 10 minutes).
        var staff = Staff(Anna, NineToFive(), Busy(Monday, "09:00", "10:10"), Busy(Monday, "12:00", "13:00"));

        var times = Times(TidyStarts.Slots(Request(staff, bufferMinutes: 10), HalfHour));

        // 10:10 is flush after the buffer before; 10:45 + 30 + 10 = 11:25 leaves 35 minutes before noon; 11:00 would
        // leave 20 and 11:15 five, and 10:15 to 10:30 leave too little before them.
        times.Where(t => t < T("12:00")).ShouldBe([T("10:10"), T("10:45")]);
    }

    [Fact]
    public void The_length_of_the_shortest_service_decides_what_a_sliver_is()
    {
        var staff = Staff(Anna, NineToFive(), Busy(Monday, "09:00", "10:00"));

        Times(TidyStarts.Slots(Request(staff), Duration.FromMinutes(15))).ShouldContain(T("10:15"), "a fifteen-minute service fits in the quarter left");
        Times(TidyStarts.Slots(Request(staff), Duration.FromMinutes(20))).ShouldNotContain(T("10:15"));
    }

    [Fact]
    public void A_day_the_rule_would_empty_falls_back_to_the_plain_grid_and_other_days_keep_the_rule()
    {
        // Monday is one hour; a 45-minute service leaves a quarter of an hour wherever it goes. Tuesday is a whole day.
        var rota = new Dictionary<IsoDayOfWeek, IReadOnlyList<TimeRange>>
        {
            [IsoDayOfWeek.Monday] = [Range("09:00", "10:00")],
            [IsoDayOfWeek.Tuesday] = [Range("09:00", "17:00")],
        };
        var staff = Staff(Anna, rota, Busy(Tuesday, "09:00", "10:00"));
        var request = Request(staff, serviceMinutes: 45, to: Tuesday);

        var slots = TidyStarts.Slots(request, HalfHour);

        var plain = AvailabilityCalculator.Slots(request);
        slots.Where(s => Day(s) == Monday).ShouldBe(plain.Where(s => Day(s) == Monday), "the plain grid, not an empty day");
        slots.Where(s => Day(s) == Monday).Select(s => s.Start.InZone(London).TimeOfDay).ShouldBe([T("09:00"), T("09:15")]);
        slots.Where(s => Day(s) == Tuesday).Select(s => s.Start.InZone(London).TimeOfDay).ShouldNotContain(T("10:15"));
    }

    [Fact]
    public void A_day_with_nothing_on_the_grid_stays_empty()
    {
        var staff = Staff(Anna, Day(IsoDayOfWeek.Tuesday, ("09:00", "17:00")));

        TidyStarts.Slots(Request(staff), HalfHour).ShouldBeEmpty("Anna does not work on Monday");
    }

    [Fact]
    public void Several_busy_blocks_and_time_off_each_shape_the_day()
    {
        var staff = Staff(
            Anna,
            NineToFive(),
            Busy(Monday, "09:00", "10:00"),
            Busy(Monday, "12:00", "12:20"),
            Busy(Monday, "15:00", "17:00"));

        var times = Times(TidyStarts.Slots(Request(staff), HalfHour));

        times.ShouldBe(
        [
            T("10:00"), T("10:30"), T("10:45"), T("11:00"), T("11:30"),
            T("12:20"), T("13:00"), T("13:15"), T("13:30"), T("13:45"), T("14:00"), T("14:30"),
        ]);
    }

    [Fact]
    public void A_flush_start_inside_the_notice_period_is_not_offered()
    {
        var staff = Staff(Anna, NineToFive(), Busy(Monday, "09:00", "10:20"));
        var now = London.AtStrictly(Monday.At(T("10:00"))).ToInstant();

        var times = Times(TidyStarts.Slots(Request(staff, now: now, noticeMinutes: 30), HalfHour));

        times.ShouldNotContain(T("10:20"), "it is sooner than the half hour's notice");
        times.ShouldAllBe(t => t >= T("10:30"));
    }

    [Fact]
    public void A_flush_start_where_the_service_does_not_fit_is_not_offered()
    {
        var staff = Staff(Anna, NineToFive(), Busy(Monday, "09:00", "10:20"), Busy(Monday, "10:40", "12:00"));

        Times(TidyStarts.Slots(Request(staff), HalfHour)).ShouldNotContain(T("10:20"), "twenty minutes is too short for the service");
    }

    [Fact]
    public void Under_anyone_a_start_goes_to_the_person_it_suits_and_a_sliver_for_all_is_not_offered()
    {
        var anna = Staff(Anna, NineToFive(), Busy(Monday, "09:00", "10:00"));
        var tom = Staff(Tom, Day(IsoDayOfWeek.Monday, ("09:00", "17:00")), Busy(Monday, "09:00", "10:15"));
        var request = Request([anna, tom]);

        var slots = TidyStarts.ForAnyStaff(request, HalfHour);

        slots.Select(s => s.Start).Distinct().Count().ShouldBe(slots.Count, "one person per start");
        AvailabilityCalculator.ForAnyStaff(request).Single(s => s.Start.InZone(London).TimeOfDay == T("10:15")).StaffMemberId.ShouldBe(Anna, "the plain choice: as quiet a day, listed first");
        slots.Single(s => s.Start.InZone(London).TimeOfDay == T("10:15")).StaffMemberId.ShouldBe(Tom, "flush for Tom, a quarter of an hour wasted for Anna");
        slots.Single(s => s.Start.InZone(London).TimeOfDay == T("10:00")).StaffMemberId.ShouldBe(Anna);
        slots.ShouldNotContain(s => s.Start.InZone(London).TimeOfDay == T("16:15"), "a quarter of an hour at the end of the day for both");
        slots.Select(s => s.Start).ShouldBeInOrder();
    }

    [Fact]
    public void Under_anyone_a_day_the_rule_would_empty_falls_back_to_the_plain_choice()
    {
        var anna = Staff(Anna, Day(IsoDayOfWeek.Monday, ("09:00", "10:00")));
        var tom = Staff(Tom, Day(IsoDayOfWeek.Monday, ("09:00", "10:00")));
        var request = Request([anna, tom], serviceMinutes: 45);

        TidyStarts.ForAnyStaff(request, HalfHour).ShouldBe(AvailabilityCalculator.ForAnyStaff(request));
    }

    [Fact]
    public void Two_parts_with_one_person_are_one_block_and_a_gap_between_parts_counts()
    {
        var anna = Staff(Anna, NineToFive(), Busy(Monday, "09:00", "10:00"));

        // 10:00–10:30 and 10:30–11:00 with Anna: one block, flush before, plenty after.
        TidyStarts.LeavesSliver(London, anna, [Span(Monday, "10:00", "10:30"), Span(Monday, "10:30", "11:00")], HalfHour).ShouldBeFalse();
        // Anna's two parts with Tom's quarter of an hour between them: the quarter is hers to waste.
        TidyStarts.LeavesSliver(London, anna, [Span(Monday, "10:00", "10:30"), Span(Monday, "10:45", "11:15")], HalfHour).ShouldBeTrue();
        // Starting at 10:15 leaves the quarter before.
        TidyStarts.LeavesSliver(London, anna, [Span(Monday, "10:15", "11:15")], HalfHour).ShouldBeTrue();
    }

    [Fact]
    public void The_rule_needs_a_shortest_service()
    {
        var staff = Staff(Anna, NineToFive());

        Should.Throw<ArgumentOutOfRangeException>(() => TidyStarts.Slots(Request(staff), Duration.Zero));
    }

    private static AvailabilityRequest Request(StaffAvailabilityInput staff, int serviceMinutes = 30, int bufferMinutes = 0, LocalDate? to = null, Instant? now = null, int noticeMinutes = 0)
        => Request([staff], serviceMinutes, bufferMinutes, to, now, noticeMinutes);

    private static AvailabilityRequest Request(StaffAvailabilityInput[] staff, int serviceMinutes = 30, int bufferMinutes = 0, LocalDate? to = null, Instant? now = null, int noticeMinutes = 0)
        => new(London, Monday, to ?? Monday, Duration.FromMinutes(serviceMinutes), Duration.FromMinutes(bufferMinutes), 15, now ?? SundayNoon, Duration.FromMinutes(noticeMinutes), 60, staff);

    private static StaffAvailabilityInput Staff(Guid id, IReadOnlyDictionary<IsoDayOfWeek, IReadOnlyList<TimeRange>> rota, params Interval[] busy)
        => new(id, rota, busy);

    private static Dictionary<IsoDayOfWeek, IReadOnlyList<TimeRange>> NineToFive() => Day(IsoDayOfWeek.Monday, ("09:00", "17:00"));

    private static Dictionary<IsoDayOfWeek, IReadOnlyList<TimeRange>> Day(IsoDayOfWeek day, params (string From, string To)[] ranges)
        => new() { [day] = [.. ranges.Select(r => Range(r.From, r.To))] };

    private static TimeRange Range(string from, string to) => new(T(from), T(to));

    private static Interval Busy(LocalDate day, string from, string to) => Span(day, from, to);

    private static Interval Span(LocalDate day, string from, string to)
        => new(London.AtStrictly(day.At(T(from))).ToInstant(), London.AtStrictly(day.At(T(to))).ToInstant());

    private static LocalTime T(string time) => NodaTime.Text.LocalTimePattern.CreateWithInvariantCulture("HH:mm").Parse(time).Value;

    private static LocalDate Day(Slot slot) => slot.Start.InZone(London).Date;

    private static List<LocalTime> Times(IEnumerable<Slot> slots) => [.. slots.Select(s => s.Start.InZone(London).TimeOfDay)];
}