using NodaTime;
using Salon.Web.Framework.Booking.Times;

namespace Salon.Tests.Unit.Booking;

/// <summary>The days a client pages through (ADR 0079, ADR 0167): two weeks at a time, from today to the salon's last day.</summary>
public class DayWindowTests
{
    private static readonly LocalDate Today = new(2026, 12, 28);

    [Theory]
    [InlineData(null, 60, 0, 13, null, 14)]
    [InlineData(-5, 60, 0, 13, null, 14)]
    [InlineData(5, 60, 5, 18, 0, 19)]
    [InlineData(56, 60, 56, 60, 42, null)]
    [InlineData(99, 60, 60, 60, 46, null)]
    [InlineData(null, 13, 0, 13, null, null)]
    [InlineData(null, 14, 0, 13, null, 14)]
    [InlineData(null, 0, 0, 0, null, null)]
    [InlineData(null, -1, 0, 0, null, null)]
    public void A_window_starts_where_it_is_asked_to_between_today_and_the_last_day(int? from, int maxAdvanceDays, int first, int last, int? earlier, int? later)
        => ShouldBe(DayWindow.StartingOn(Day(from), Today, maxAdvanceDays), first, last, earlier, later);

    [Theory]
    [InlineData(0, 0, 13, null, 14)]
    [InlineData(13, 0, 13, null, 14)]
    [InlineData(14, 14, 27, 0, 28)]
    [InlineData(40, 28, 41, 14, 42)]
    [InlineData(60, 56, 60, 42, null)]
    [InlineData(-3, 0, 13, null, 14)]
    [InlineData(200, 56, 60, 42, null)]
    public void The_window_that_holds_a_day_is_one_the_arrows_lead_to(int day, int first, int last, int? earlier, int? later)
        => ShouldBe(DayWindow.Holding(Today.PlusDays(day), Today, 60), first, last, earlier, later);

    [Fact]
    public void Its_days_say_which_of_them_have_a_free_time()
    {
        var window = DayWindow.StartingOn(null, Today, 2);

        window.Days(d => d == Today.PlusDays(1)).ShouldBe([new(Today, false), new(Today.PlusDays(1), true), new(Today.PlusDays(2), false)]);
        window.Holds(Today.PlusDays(2)).ShouldBeTrue();
        window.Holds(Today.PlusDays(3)).ShouldBeFalse();
        window.Holds(Today.PlusDays(-1)).ShouldBeFalse();
    }

    private static LocalDate? Day(int? ahead) => ahead is { } days ? Today.PlusDays(days) : null;

    private static void ShouldBe(DayWindow window, int first, int last, int? earlier, int? later)
        => (window.First, window.Last, window.EarlierFrom, window.LaterFrom).ShouldBe((Today.PlusDays(first), Today.PlusDays(last), Day(earlier), Day(later)));
}