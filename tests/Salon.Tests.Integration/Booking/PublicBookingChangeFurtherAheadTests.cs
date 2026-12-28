using System.Net;
using System.Text.RegularExpressions;
using NodaTime;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Booking;

/// <summary>
/// The client's change page reaches as far ahead as the salon lets clients book (ADR 0167), over the same days, arrows and
/// month as the booking's time page.
/// </summary>
public partial class PublicBookingTests
{
    [Fact]
    public async Task The_change_page_shows_the_same_days_as_the_time_page_up_to_the_last_day_the_salon_takes()
    {
        await SaveSettingsAsync(_studio.Id, s => s.MaxAdvanceDays = 30);
        using var client = factory.ClientFor(HostA);
        var (appointment, _) = await BookThroughTheFlowAsync(client, At(10, 0), _annaId);
        var changePath = $"/book/change/{appointment.PublicToken}";
        var today = _day.PlusDays(-1);

        var seen = new List<string>();
        foreach (var from in new[] { today, today.PlusDays(14), today.PlusDays(28) })
        {
            var change = await GetAsync(client, $"{changePath}?date={Iso(from)}&from={Iso(from)}");
            var time = await GetAsync(client, $"/book/{_serviceId}?date={Iso(from)}&from={Iso(from)}&staff={_annaId}");
            DayDates(change).ShouldBe(DayDates(time));
            Month(change).ShouldBe(Month(time));
            change.Contains("data-testid=\"earlier-days\"", StringComparison.Ordinal).ShouldBe(from > today);
            change.Contains("data-testid=\"later-days\"", StringComparison.Ordinal).ShouldBe(from < today.PlusDays(28));
            seen.AddRange(DayDates(change));
        }

        seen.ShouldBe(Enumerable.Range(0, 31).Select(d => Iso(today.PlusDays(d))), "every day once, today to the thirtieth day ahead");
        (await GetAsync(client, changePath)).ShouldContain($"href=\"{changePath}?from={Iso(today.PlusDays(14))}&staff={_annaId}#days\"");

        // The last day can be tapped and its time taken; the day after it cannot.
        var lastDay = today.PlusDays(30);
        var page = await GetAsync(client, $"{changePath}?date={Iso(lastDay)}");
        page.ShouldContain(SlotButton(On(lastDay, 11)));
        var tooFar = await PostChangeAsync(client, changePath, On(lastDay.PlusDays(1), 11), _annaId, page);
        WebUtility.HtmlDecode(await tooFar.Content.ReadAsStringAsync()).ShouldContain("data-testid=\"change-message\"");
        var moved = await PostChangeAsync(client, changePath, On(lastDay, 11), _annaId, page);
        WebUtility.HtmlDecode(await moved.Content.ReadAsStringAsync()).ShouldContain("Your appointment has been moved.");
        (await AppointmentsAsync(_studio.Id)).ShouldHaveSingleItem().Start.ShouldBe(On(lastDay, 11));

        // Changing it again opens on the visit's own day, not two weeks before it.
        var again = await GetAsync(client, changePath);
        ChosenDay(again).ShouldBe(Iso(lastDay));
        DayDates(again)[0].ShouldBe(Iso(today.PlusDays(28)));
    }

    [Fact]
    public async Task A_time_taken_meanwhile_on_a_later_day_asks_again_on_that_day()
    {
        using var client = factory.ClientFor(HostA);
        var (appointment, _) = await BookThroughTheFlowAsync(client, At(10, 0), _annaId);
        var changePath = $"/book/change/{appointment.PublicToken}";
        var later = _day.PlusDays(39);
        var page = await GetAsync(client, $"{changePath}?date={Iso(later)}");
        page.ShouldContain(SlotButton(On(later, 11)));
        await BookAtTheDeskAsync(await CreateClientAsync(_studio.Id, "Sophie", "Smith", "07700 900456"), _annaId, On(later, 11));

        var taken = await PostChangeAsync(client, changePath, On(later, 11), _annaId, page);

        var again = WebUtility.HtmlDecode(await taken.Content.ReadAsStringAsync());
        again.ShouldContain("data-testid=\"change-message\"");
        ChosenDay(again).ShouldBe(Iso(later));
        again.ShouldNotContain(SlotButton(On(later, 11)));
        again.ShouldContain(SlotButton(On(later, 12)));
    }

    [Fact]
    public async Task The_change_page_keeps_the_salons_notice()
    {
        using var client = factory.ClientFor(HostA);
        var (appointment, _) = await BookThroughTheFlowAsync(client, At(10, 0), _annaId);
        var changePath = $"/book/change/{appointment.PublicToken}";
        await SaveSettingsAsync(_studio.Id, s => s.MinNoticeMinutes = 3 * 24 * 60);

        (await GetAsync(client, $"{changePath}?date={Iso(_day)}")).ShouldContain("data-testid=\"no-slots\"");
        (await GetAsync(client, $"{changePath}?date={Iso(_day.PlusDays(4))}")).ShouldContain("data-testid=\"slot\"");
    }

    private static Instant On(LocalDate day, int hour) => London.AtLeniently(day.At(new LocalTime(hour, 0))).ToInstant();

    private static List<string> DayDates(string html) => [.. DayDatePattern().Matches(html).Select(m => m.Groups["date"].Value)];

    private static string ChosenDay(string html) => ChosenDayPattern().Match(html).Groups["date"].Value;

    private static string Month(string html) => MonthPattern().Match(html).Groups["month"].Value;

    [GeneratedRegex("href=\"[^\"]*[?]date=(?<date>[0-9-]+)[^\"]*\"[^>]*data-testid=\"day\"")]
    private static partial Regex DayDatePattern();

    [GeneratedRegex("href=\"[^\"]*[?]date=(?<date>[0-9-]+)[^\"]*\"[^>]*aria-current=\"date\"[^>]*data-testid=\"day\"")]
    private static partial Regex ChosenDayPattern();

    [GeneratedRegex("data-testid=\"month\">(?<month>[^<]+)<")]
    private static partial Regex MonthPattern();
}