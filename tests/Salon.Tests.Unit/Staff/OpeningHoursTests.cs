using NodaTime;
using Salon.Core.Staff;

namespace Salon.Tests.Unit.Staff;

/// <summary>
/// The salon's opening hours as clients read them (ADR 0108): there is no table of opening hours, so each weekday runs
/// from the earliest start to the latest end of anybody's rota, and a day nobody works is closed. "Open now" is read
/// off that week at the salon's local time.
/// </summary>
public class OpeningHoursTests
{
    private static readonly Guid Anna = Guid.CreateVersion7();
    private static readonly Guid Tom = Guid.CreateVersion7();
    private static readonly Guid Priya = Guid.CreateVersion7();

    /// <summary>
    /// Anna Tuesday to Saturday 10–18, Tom weekdays 9–13 and 14–17, Priya Monday, Wednesday and Friday 9–15: the demo
    /// team. Sunday nobody works.
    /// </summary>
    private static readonly IReadOnlyList<WorkingHours> Team =
    [
        .. Days(Anna, (10, 0, 18, 0), IsoDayOfWeek.Tuesday, IsoDayOfWeek.Wednesday, IsoDayOfWeek.Thursday, IsoDayOfWeek.Friday, IsoDayOfWeek.Saturday),
        .. Days(Tom, (9, 0, 13, 0), IsoDayOfWeek.Monday, IsoDayOfWeek.Tuesday, IsoDayOfWeek.Wednesday, IsoDayOfWeek.Thursday, IsoDayOfWeek.Friday),
        .. Days(Tom, (14, 0, 17, 0), IsoDayOfWeek.Monday, IsoDayOfWeek.Tuesday, IsoDayOfWeek.Wednesday, IsoDayOfWeek.Thursday, IsoDayOfWeek.Friday),
        .. Days(Priya, (9, 0, 15, 0), IsoDayOfWeek.Monday, IsoDayOfWeek.Wednesday, IsoDayOfWeek.Friday),
    ];

    [Fact]
    public void Without_a_rota_every_day_is_closed_and_there_is_nothing_to_say_about_now()
    {
        var week = OpeningHours.Week([]);

        week.Select(d => d.Day).ShouldBe([IsoDayOfWeek.Monday, IsoDayOfWeek.Tuesday, IsoDayOfWeek.Wednesday, IsoDayOfWeek.Thursday, IsoDayOfWeek.Friday, IsoDayOfWeek.Saturday, IsoDayOfWeek.Sunday]);
        week.ShouldAllBe(d => d.Hours == null && !d.IsOpen);
        OpeningHours.HasHours(week).ShouldBeFalse();
        OpeningHours.At(week, new LocalDateTime(2026, 12, 7, 12, 0)).ShouldBeNull();
    }

    [Fact]
    public void Each_day_runs_from_the_earliest_start_to_the_latest_end_of_anybody_working()
    {
        var week = OpeningHours.Week(Team);

        week.Select(d => d.Hours).ShouldBe(
        [
            Range(9, 0, 17, 0),
            Range(9, 0, 18, 0),
            Range(9, 0, 18, 0),
            Range(9, 0, 18, 0),
            Range(9, 0, 18, 0),
            Range(10, 0, 18, 0),
            null,
        ]);
        week[6].IsOpen.ShouldBeFalse();
        OpeningHours.HasHours(week).ShouldBeTrue();
    }

    [Fact]
    public void The_order_of_the_rows_does_not_matter()
    {
        OpeningHours.Week(Team.Reverse()).ShouldBe(OpeningHours.Week(Team));
    }

    [Fact]
    public void Open_during_the_day_says_when_it_closes_today()
    {
        // Tuesday 8 December 2026, noon.
        var state = OpeningHours.At(OpeningHours.Week(Team), new LocalDateTime(2026, 12, 8, 12, 0)).ShouldNotBeNull();

        state.IsOpen.ShouldBeTrue();
        state.Day.ShouldBe(IsoDayOfWeek.Tuesday);
        state.Time.ShouldBe(new LocalTime(18, 0));
        state.IsToday.ShouldBeTrue();
    }

    [Fact]
    public void A_gap_between_two_people_s_hours_is_still_open_because_the_table_says_so()
    {
        // Monday at half past one: the only person is at lunch, and the table says 09:00 – 17:00.
        var lunch = OpeningHours.At(OpeningHours.Week(Days(Tom, (9, 0, 13, 0), IsoDayOfWeek.Monday).Concat(Days(Tom, (14, 0, 17, 0), IsoDayOfWeek.Monday)).ToList()), new LocalDateTime(2026, 12, 7, 13, 30)).ShouldNotBeNull();

        lunch.IsOpen.ShouldBeTrue();
        lunch.Time.ShouldBe(new LocalTime(17, 0));
    }

    [Fact]
    public void Before_the_first_person_starts_it_opens_later_today()
    {
        var state = OpeningHours.At(OpeningHours.Week(Team), new LocalDateTime(2026, 12, 12, 8, 15)).ShouldNotBeNull();

        state.IsOpen.ShouldBeFalse();
        state.Day.ShouldBe(IsoDayOfWeek.Saturday);
        state.Time.ShouldBe(new LocalTime(10, 0));
        state.IsToday.ShouldBeTrue();
    }

    [Fact]
    public void At_closing_time_it_is_closed_and_opens_the_next_morning()
    {
        var state = OpeningHours.At(OpeningHours.Week(Team), new LocalDateTime(2026, 12, 8, 18, 0)).ShouldNotBeNull();

        state.IsOpen.ShouldBeFalse();
        state.Day.ShouldBe(IsoDayOfWeek.Wednesday);
        state.Time.ShouldBe(new LocalTime(9, 0));
        state.IsToday.ShouldBeFalse();
    }

    [Theory]
    [InlineData(12, 23, 59)]
    [InlineData(13, 0, 0)]
    [InlineData(13, 12, 0)]
    [InlineData(13, 23, 59)]
    public void Across_midnight_and_over_a_closed_sunday_it_opens_on_monday(int day, int hour, int minute)
    {
        // Saturday night, the stroke of Sunday, Sunday noon (a closed day) and the last minute of Sunday, December 2026.
        var state = OpeningHours.At(OpeningHours.Week(Team), new LocalDateTime(2026, 12, day, hour, minute)).ShouldNotBeNull();

        state.IsOpen.ShouldBeFalse();
        state.Day.ShouldBe(IsoDayOfWeek.Monday);
        state.Time.ShouldBe(new LocalTime(9, 0));
        state.IsToday.ShouldBeFalse();
    }

    [Fact]
    public void Just_after_midnight_it_opens_later_the_same_day()
    {
        var state = OpeningHours.At(OpeningHours.Week(Team), new LocalDateTime(2026, 12, 14, 0, 5)).ShouldNotBeNull();

        state.IsOpen.ShouldBeFalse();
        state.Day.ShouldBe(IsoDayOfWeek.Monday);
        state.Time.ShouldBe(new LocalTime(9, 0));
        state.IsToday.ShouldBeTrue();
    }

    [Fact]
    public void A_salon_open_one_day_a_week_opens_on_that_day_next_week_once_it_has_closed()
    {
        var week = OpeningHours.Week(Days(Anna, (9, 30, 18, 0), IsoDayOfWeek.Thursday));

        // Thursday 10 December 2026 in the evening.
        var state = OpeningHours.At(week, new LocalDateTime(2026, 12, 10, 19, 0)).ShouldNotBeNull();

        state.IsOpen.ShouldBeFalse();
        state.Day.ShouldBe(IsoDayOfWeek.Thursday);
        state.Time.ShouldBe(new LocalTime(9, 30));
        state.IsToday.ShouldBeFalse();
    }

    private static TimeRange Range(int startHour, int startMinute, int endHour, int endMinute)
        => new(new LocalTime(startHour, startMinute), new LocalTime(endHour, endMinute));

    private static IEnumerable<WorkingHours> Days(Guid staff, (int StartHour, int StartMinute, int EndHour, int EndMinute) range, params IsoDayOfWeek[] days)
        => days.Select(day => new WorkingHours
        {
            StaffMemberId = staff,
            Day = day,
            Start = new LocalTime(range.StartHour, range.StartMinute),
            End = new LocalTime(range.EndHour, range.EndMinute),
        });
}