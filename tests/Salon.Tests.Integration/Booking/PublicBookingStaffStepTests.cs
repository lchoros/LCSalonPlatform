using System.Net;
using System.Text.RegularExpressions;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Booking;

/// <summary>
/// The staff step (ADR 0104): after the service the client is asked who they would like, on a page of its own, before
/// the days and times. The people are faces to tap, as in the time page's own sheet, and the step names no price
/// (the owner, 2026-12-08). The salon is the one of <see cref="PublicBookingTests"/>: Anna and Tom both do a 30-minute
/// cut at £20.
/// </summary>
public partial class PublicBookingTests
{
    [Fact]
    public async Task The_staff_step_comes_after_the_service_and_every_answer_leads_to_the_times()
    {
        using var client = factory.ClientFor(HostA);

        var list = await GetAsync(client, "/book");
        list.ShouldContain($"href=\"/book/{_serviceId}/staff\" data-testid=\"book-service\"");

        var page = await GetAsync(client, $"/book/{_serviceId}/staff");

        page.ShouldContain("data-testid=\"staff-step-title\">Who would you like?</h1>");
        page.ShouldContain("data-testid=\"staff-step-service-name\">Cut</p>");
        // The people are faces to tap, side by side; the step is about who, so it names no price and no length.
        page.ShouldContain("class=\"staff-faces\" data-testid=\"staff-step-list\"");
        page.ShouldNotContain("£", Case.Sensitive, "who with is asked without prices");
        page.ShouldNotContain("30 min", Case.Sensitive, "who with is asked without lengths");
        page.ShouldContain("data-testid=\"step\">Step 2 of 4</p>");
        page.ShouldContain("data-testid=\"step-short\">Step 1 of 3</p>");
        StaffStepNames(page).ShouldBe(["Anna", "Tom"]);
        // "Anyone available" is the first answer; each answer goes on to the time page with it.
        StaffStepAnswers(page).ShouldBe([$"/book/{_serviceId}?staff=any", $"/book/{_serviceId}?staff={_annaId}", $"/book/{_serviceId}?staff={_tomId}"]);
        page.ShouldContain("href=\"/book\" class=\"back-link\" data-testid=\"staff-step-back\"");
        page.ShouldNotContain("data-testid=\"staff-step-for\"", Case.Sensitive, "with one service there is nothing to say which");

        (await client.GetAsync(new Uri($"/book/{Guid.NewGuid()}/staff", UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task The_staff_step_sends_the_client_straight_to_the_times_when_there_is_nothing_to_ask()
    {
        await SetOffersAsync(_tomId, _serviceId, offers: false);
        using var client = ClientOn(factory);

        // Only Anna does the cut: there is no choice to make. A day asked for on the way is kept.
        var alone = await client.GetAsync(new Uri($"/book/{_serviceId}/staff?date={Iso(_day)}", UriKind.Relative));

        alone.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        alone.Headers.Location!.OriginalString.ShouldBe($"/book/{_serviceId}?date={Iso(_day)}");
    }

    [Fact]
    public async Task The_staff_step_goes_on_when_the_answer_is_given_and_shows_it_when_asked_again()
    {
        using var client = ClientOn(factory);

        var answered = await client.GetAsync(new Uri($"/book/{_serviceId}/staff?staff={_annaId}", UriKind.Relative));
        answered.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        answered.Headers.Location!.OriginalString.ShouldBe($"/book/{_serviceId}?staff={_annaId}");

        // Asked again for that service on purpose: the answer given is marked.
        var again = WebUtility.HtmlDecode(await (await client.GetAsync(new Uri($"/book/{_serviceId}/staff?staff={_annaId}&line=0", UriKind.Relative))).Content.ReadAsStringAsync());
        again.ShouldContain($"href=\"/book/{_serviceId}?staff={_annaId}\" class=\"staff-face is-on\" aria-current=\"true\" data-testid=\"staff-step-option\"");
    }

    [Fact]
    public async Task The_staff_step_names_no_price_even_where_people_charge_differently()
    {
        await AddOverridesAsync(_studio.Id, tomPrice: 25m, tomMinutes: 45, priyaOffers: false);
        using var client = factory.ClientFor(HostA);

        var page = await GetAsync(client, $"/book/{_serviceId}/staff");

        StaffStepNames(page).ShouldBe(["Anna", "Tom"], "Priya does not offer the cut");
        // Tom's own price and length are said on the time page, once he is chosen; here the question is only who.
        page.ShouldNotContain("£", Case.Sensitive, "who with is asked without prices");
        page.ShouldNotContain("45 min", Case.Sensitive, "who with is asked without lengths");

        var times = await GetAsync(client, $"/book/{_serviceId}?staff={_tomId}");
        times.ShouldContain("£25.00");
    }

    [Fact]
    public async Task An_added_service_has_its_own_staff_step_before_the_times()
    {
        var colour = await AddTimedServiceAsync("Colour", 45, 30m);
        using var host = SeveralServicesOn();
        using var client = ClientOn(host);

        // The list that adds a service leads to the staff step for it; who does the first, the day and the time
        // tapped ride along (the owner, 2026-12-08: the time is not chosen again while the longer visit fits).
        var list = await GetAsync(client, $"/book?add={_serviceId}&staff={_annaId}&date={Iso(_day)}&start=2026-01-01T09%3A00%3A00Z");
        list.ShouldContain($"href=\"/book/{_serviceId}/staff?also={colour}&staff={_annaId}&date={Iso(_day)}&start=2026-01-01T09%3A00%3A00Z\" data-testid=\"book-service\"");

        // The staff step hands the time on with every answer.
        var timed = await GetAsync(client, $"/book/{_serviceId}/staff?also={colour}&staff={_annaId}&date={Iso(_day)}&start=2026-01-01T09%3A00%3A00Z");
        StaffStepAnswers(timed)[0].ShouldBe($"/book/{_serviceId}?staff={_annaId}&also={colour}&with=any&date={Iso(_day)}&start=2026-01-01T09%3A00%3A00Z");

        var page = await GetAsync(client, $"/book/{_serviceId}/staff?also={colour}&staff={_annaId}&date={Iso(_day)}");

        page.ShouldContain("data-testid=\"staff-step-service-name\">Colour</p>");
        page.ShouldContain("data-testid=\"staff-step-for\">Who would you like for Colour?</p>");
        StaffStepAnswers(page).ShouldBe(
        [
            $"/book/{_serviceId}?staff={_annaId}&also={colour}&with=any&date={Iso(_day)}",
            $"/book/{_serviceId}?staff={_annaId}&also={colour}&with={_annaId}&date={Iso(_day)}",
            $"/book/{_serviceId}?staff={_annaId}&also={colour}&with={_tomId}&date={Iso(_day)}",
        ]);
        // Back is to the list it was picked from, which adds to the booking as it was.
        page.ShouldContain($"href=\"/book?add={_serviceId}&staff={_annaId}&date={Iso(_day)}\" class=\"back-link\" data-testid=\"staff-step-back\"");
        page.ShouldContain("← Back to the services</a>");

        // Two answers owed: the first is asked first, and its answer leads to the next one's step.
        var both = await GetAsync(client, $"/book/{_serviceId}/staff?also={colour}");
        both.ShouldContain("data-testid=\"staff-step-service-name\">Cut</p>");
        StaffStepAnswers(both)[1].ShouldBe($"/book/{_serviceId}/staff?staff={_annaId}&also={colour}");
    }

    private static List<string> StaffStepNames(string page)
        => [.. StaffStepName().Matches(page).Select(m => m.Groups[1].Value)];

    private static List<string> StaffStepAnswers(string page)
        => [.. StaffStepAnswer().Matches(page).Select(m => m.Groups[1].Value)];

    [GeneratedRegex("data-testid=\"staff-step-name\">([^<]+)</span>")]
    private static partial Regex StaffStepName();

    [GeneratedRegex("<a href=\"([^\"]+)\"[^>]*data-testid=\"staff-step-(?:any|option)\"")]
    private static partial Regex StaffStepAnswer();
}