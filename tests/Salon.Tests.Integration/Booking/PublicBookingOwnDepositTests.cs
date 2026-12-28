using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using NodaTime;
using NodaTime.Text;
using Salon.Api.Contracts.Booking;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Booking;

/// <summary>
/// The deposit said before booking is the one that will be asked for (ADR 0170). A client we know is told by their own
/// rule; a visitor who has proven nothing sees what anybody sees; and where the code shows that the salon asks this
/// client for more, nothing is booked until they have seen the amount. The cut costs £20.
/// </summary>
public partial class PublicBookingTests
{
    private const string DepositTerms = "data-testid=\"deposit-terms\"";
    private const string DepositRecheck = "data-testid=\"deposit-recheck\"";
    private const string DepositChanged = "data-testid=\"done-deposit-changed\"";

    [Theory]
    [InlineData(100, "£20.00", 20)]
    [InlineData(0, null, 0)]
    [InlineData(null, "£5.00", 5)]
    public async Task A_signed_in_client_is_told_the_deposit_they_will_be_asked_for(int? own, string? shown, int booked)
    {
        await AskEverybodyAsync(25m);
        await SetClientDepositAsync(await CreateClientAsync(_studio.Id, "Olivia", "Brown", Phone), own);
        using var client = factory.ClientFor(HostA);
        var details = DetailsPath(At(10, 0), _annaId);
        await SignInFromAsync(client, details, Phone, PhoneE164, stay: false);

        var page = await GetAsync(client, details);

        if (shown is null)
        {
            page.ShouldNotContain(DepositTerms);
        }
        else
        {
            page.ShouldContain($"A deposit of {shown} secures this visit.");
        }

        page.ShouldNotContain(DepositRecheck);
        var done = await ConfirmAsync(client, page, At(10, 0));
        (await AppointmentsAsync(_studio.Id)).ShouldHaveSingleItem().DepositAmount.ShouldBe(booked);
        done.ShouldStartWith("/book/done/");
        (await GetAsync(client, done)).ShouldNotContain(DepositChanged, customMessage: "what was said is what is asked for");
    }

    [Fact]
    public async Task The_own_rule_counts_for_every_service_of_a_visit_and_for_a_time_that_went()
    {
        await AskEverybodyAsync(25m);
        await SetServiceDepositAsync(0m);
        var colour = await AddTimedServiceAsync("Colour", 45, 30m);
        await SetClientDepositAsync(await CreateClientAsync(_studio.Id, "Olivia", "Brown", Phone), 50m);
        using var host = SeveralServicesOn();
        using var client = ClientOn(host);
        var start = (await VisitStartsAsync([_serviceId, colour], _annaId))[0];
        var details = $"{DetailsPath(start, _annaId)}&also={colour}&with={_annaId}";
        (await GetAsync(client, details)).ShouldContain("A deposit of £7.50 secures this visit.", customMessage: "a quarter of the colour, nothing for the cut");
        await SignInOnAsync(host, client, details);

        var page = await GetAsync(client, details);

        page.ShouldContain("A deposit of £25.00 secures this visit.", customMessage: "half of both");
        var fields = new Dictionary<string, string>
        {
            ["Start"] = InstantPattern.ExtendedIso.Format(start),
            ["StaffMemberId"] = _annaId.ToString(),
            ["Also"] = colour.ToString(),
            ["With"] = _annaId.ToString(),
        };
        (await PostAsync(client, $"/book/{_serviceId}/confirm", new(fields), page)).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await AppointmentsAsync(_studio.Id)).Sum(a => a.DepositAmount).ShouldBe(25m);

        // On another device, when the time has gone: the page that says so still says the own amount.
        using var later = ClientOn(host);
        await SignInOnAsync(host, later, details);
        var refused = await PostAsync(later, $"/book/{_serviceId}/confirm", new(fields), await GetAsync(later, details));
        refused.StatusCode.ShouldBe(HttpStatusCode.OK);
        WebUtility.HtmlDecode(await refused.Content.ReadAsStringAsync()).ShouldContain("A deposit of £25.00 secures this visit.");
    }

    [Fact]
    public async Task Whoever_types_a_clients_number_learns_nothing_of_their_rule()
    {
        await AskEverybodyAsync(25m);
        await SetClientDepositAsync(await CardAsync("Olivia", "Brown", Phone, OliviaEmail), 100m);
        await CardAsync("Mia", "Clark", "07700 900456", "mia@example.com");
        foreach (var (phone, email) in new[] { (Phone, OliviaEmail), ("07700 900456", "mia@example.com"), ("07700 900789", "nobody@example.com") })
        {
            using var visitor = factory.ClientFor(HostA);
            var details = DetailsPath(At(10, 0), _annaId);
            var before = await GetAsync(visitor, details);
            before.ShouldContain("A deposit of £5.00 secures this visit.");
            var fields = Fields(At(10, 0), _annaId);
            (fields["Phone"], fields["Email"], fields["FirstName"]) = (phone, email, string.Empty);

            // The form sent back for a missing name, the page that asks for the code, a wrong code, and the form again.
            var again = WebUtility.HtmlDecode(await (await PostAsync(visitor, $"/book/{_serviceId}/details", new(fields), before)).Content.ReadAsStringAsync());
            again.ShouldContain("A deposit of £5.00 secures this visit.");
            fields["FirstName"] = "Sam";
            var asked = await PostAsync(visitor, $"/book/{_serviceId}/details", new(fields), before);
            var verifyPath = asked.Headers.Location.ShouldNotBeNull().OriginalString;
            verifyPath.ShouldStartWith("/book/verify/");
            var codePage = await GetAsync(visitor, verifyPath);
            codePage.ShouldNotContain("deposit", Case.Insensitive);
            var wrong = await PostAsync(visitor, verifyPath, new() { ["Code"] = "000000" }, codePage);
            wrong.StatusCode.ShouldBe(HttpStatusCode.OK);
            (await wrong.Content.ReadAsStringAsync()).ShouldNotContain("deposit", Case.Insensitive);
            (await GetAsync(visitor, details)).ShouldContain("A deposit of £5.00 secures this visit.");
        }

        (await AppointmentsAsync(_studio.Id)).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_code_that_shows_a_higher_deposit_books_nothing_until_the_client_has_seen_it()
    {
        await AskEverybodyAsync(25m);
        var olivia = await CreateClientAsync(_studio.Id, "Olivia", "Brown", Phone);
        await SetClientDepositAsync(olivia, 100m);
        using var client = factory.ClientFor(HostA);

        var verified = await PostCodeAsync(client, await StartAsync(client, Fields(At(10, 0), _annaId)), factory.Sms.LastCodeFor(PhoneE164)!);

        verified.StatusCode.ShouldBe(HttpStatusCode.Redirect, await verified.Content.ReadAsStringAsync());
        (await AppointmentsAsync(_studio.Id)).ShouldBeEmpty("the client was told £5 and has not seen £20 yet");
        var back = verified.Headers.Location.ShouldNotBeNull().OriginalString;
        back.ShouldStartWith(DetailsPath(At(10, 0), _annaId));
        SetCookies(verified, ClientCookie).ShouldNotBeEmpty("the code proved who they are");
        var page = await GetAsync(client, back);
        page.ShouldContain(DepositRecheck);
        page.ShouldContain("Your visit is not booked yet.");
        page.ShouldContain("A deposit of £20.00 secures this visit.");
        page.ShouldContain("data-testid=\"signed-in-name\">Olivia Brown<");

        var done = await ConfirmAsync(client, page, At(10, 0));

        var visit = (await AppointmentsAsync(_studio.Id)).ShouldHaveSingleItem();
        (visit.ClientId, visit.DepositAmount).ShouldBe((olivia, 20m));
        (await VerificationsAsync(_studio.Id)).ShouldHaveSingleItem("one code for the whole booking");
        (await GetAsync(client, done)).ShouldNotContain(DepositChanged, customMessage: "it was said before");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_higher_deposit_does_not_hide_that_the_visit_can_no_longer_be_booked(bool service)
    {
        await AskEverybodyAsync(25m);
        await SetClientDepositAsync(await CreateClientAsync(_studio.Id, "Olivia", "Brown", Phone), 100m);
        using var client = factory.ClientFor(HostA);
        var verifyPath = await StartAsync(client, Fields(At(10, 0), _annaId));
        var page = await GetAsync(client, verifyPath);
        await SwitchOffAsync(service);

        var response = await PostAsync(client, verifyPath, new() { ["Code"] = factory.Sms.LastCodeFor(PhoneE164)! }, page);

        await ShouldSayNotOfferedAsync(response, "verify-message", "start-again");
        (await AppointmentsAsync(_studio.Id)).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_higher_deposit_is_shown_again_for_the_whole_visit_that_was_chosen()
    {
        await AskEverybodyAsync(25m);
        var colour = await AddTimedServiceAsync("Colour", 45, 30m);
        await SetClientDepositAsync(await CreateClientAsync(_studio.Id, "Olivia", "Brown", Phone), 100m);
        using var host = SeveralServicesOn();
        using var client = ClientOn(host);
        var start = (await VisitStartsAsync([_serviceId, colour], _annaId))[0];
        var fields = Fields(start, _annaId);
        (fields["Also"], fields["With"]) = (colour.ToString(), _annaId.ToString());
        var posted = await PostAsync(client, $"/book/{_serviceId}/details", fields, await GetAsync(client, $"{DetailsPath(start, _annaId)}&also={colour}"));

        var verified = await PostCodeAsync(client, posted.Headers.Location!.OriginalString, SmsOf(host).LastCodeFor(PhoneE164)!);

        var back = verified.Headers.Location!.OriginalString;
        back.ShouldContain($"also={colour}");
        back.ShouldContain($"with={_annaId}");
        var page = await GetAsync(client, back);
        page.ShouldContain("Cut + Colour");
        page.ShouldContain("A deposit of £50.00 secures this visit.");
        (await AppointmentsAsync(_studio.Id)).ShouldBeEmpty();
    }

    [Theory]
    [InlineData(0, "The salon asks you for no deposit")]
    [InlineData(10, "The salon asks you for a deposit of £2.00")]
    public async Task A_lower_deposit_books_at_once_and_the_confirmation_says_so(int own, string sentence)
    {
        await AskEverybodyAsync(25m);
        await SetClientDepositAsync(await CreateClientAsync(_studio.Id, "Olivia", "Brown", Phone), own);
        using var client = factory.ClientFor(HostA);

        var (visit, donePath) = await BookThroughTheFlowAsync(client, At(10, 0), _annaId);

        visit.DepositAmount.ShouldBe(own * 0.2m);
        var done = await GetAsync(client, donePath);
        done.ShouldContain(DepositChanged);
        done.ShouldContain(sentence);
    }

    [Fact]
    public async Task Where_clients_cannot_sign_in_the_visit_is_booked_and_the_confirmation_says_the_higher_deposit()
    {
        await AskEverybodyAsync(25m);
        await SetClientDepositAsync(await CreateClientAsync(_studio.Id, "Olivia", "Brown", Phone), 100m);
        using var host = factory.WithWebHostBuilder(b => b.ConfigureAppConfiguration(c =>
            c.AddInMemoryCollection(new Dictionary<string, string?> { ["Features:ClientPortal"] = "false" })));
        using var client = ClientOn(host);

        var (visit, donePath) = await BookOnAsync(host, client, At(10, 0));

        visit.DepositAmount.ShouldBe(20m);
        var done = await GetAsync(client, donePath);
        done.ShouldContain(DepositChanged);
        done.ShouldContain("The salon asks you for a deposit of £20.00");
    }

    [Fact]
    public async Task With_the_address_first_a_known_client_sees_their_own_deposit_and_a_card_without_a_number_sees_it_before_booking()
    {
        await AskEverybodyAsync(25m);
        await SetClientDepositAsync(await CardAsync("Olivia", "Brown", Phone, OliviaEmail), 100m);
        await SetClientDepositAsync(await CardAsync("Mia", "Clark", null!, "mia@example.com"), 50m);
        await using var host = GetStartedOn();
        var details = DetailsPath(At(10, 0), _annaId);
        using (var olivia = ClientOf(host, HostA))
        {
            await ProveAsync(host, olivia, OliviaEmail);
            (await GetAsync(olivia, details)).ShouldContain("A deposit of £20.00 secures this visit.");
        }

        // Mia cannot be signed in without a number: the form asks for it, and then the card is hers.
        using var mia = ClientOf(host, HostA);
        await ProveAsync(host, mia, "mia@example.com");
        var fields = Fields(At(10, 0), _annaId);
        (fields["FirstName"], fields["LastName"], fields["Phone"]) = ("Mia", "Clark", "07700 900456");

        var posted = await PostAsync(mia, $"/book/{_serviceId}/details", fields, await GetAsync(mia, details));

        posted.StatusCode.ShouldBe(HttpStatusCode.Redirect, await posted.Content.ReadAsStringAsync());
        (await AppointmentsAsync(_studio.Id)).ShouldBeEmpty();
        var page = await GetAsync(mia, posted.Headers.Location!.OriginalString);
        page.ShouldContain(DepositRecheck);
        page.ShouldContain("A deposit of £10.00 secures this visit.");
        await ConfirmAsync(mia, page, At(10, 0));
        (await AppointmentsAsync(_studio.Id)).ShouldHaveSingleItem().DepositAmount.ShouldBe(10m);
    }

    [Fact]
    public async Task The_card_page_takes_exactly_the_own_deposit_that_was_shown_and_booked()
    {
        await AskEverybodyAsync(25m);
        await SetClientDepositAsync(await CreateClientAsync(_studio.Id, "Olivia", "Brown", Phone), 100m);
        var (host, stripe) = StripeHost();
        using var disposeHost = host;
        using var client = BrowserFor(host, HostA);
        var details = DetailsPath(At(10, 0), _annaId);
        await SignInOnAsync(host, client, details);
        var page = await GetAsync(client, details);
        page.ShouldContain("A deposit of £20.00 secures this visit. Once you have booked, you pay it by card");

        var payPath = await ConfirmAsync(client, page, At(10, 0));
        await client.GetAsync(new Uri(payPath, UriKind.Relative));

        var visit = (await AppointmentsAsync(_studio.Id)).ShouldHaveSingleItem();
        payPath.ShouldBe($"/book/pay/{visit.Id}");
        visit.DepositAmount.ShouldBe(20m);
        stripe.Requests.ShouldHaveSingleItem().AmountMinor.ShouldBe(2000);
    }

    [Fact]
    public async Task An_amount_that_changed_is_read_before_the_card_page_opens()
    {
        await AskEverybodyAsync(100m);
        await SetClientDepositAsync(await CreateClientAsync(_studio.Id, "Olivia", "Brown", Phone), 25m);
        var (host, stripe) = StripeHost();
        using var disposeHost = host;
        using var client = BrowserFor(host, HostA);

        var (visit, donePath) = await BookOnAsync(host, client, At(10, 0));

        donePath.ShouldStartWith($"/book/done/{visit.Id}");
        var done = await GetAsync(client, donePath);
        done.ShouldContain("The salon asks you for a deposit of £5.00");
        done.ShouldContain("data-testid=\"pay-deposit\"");
        await client.GetAsync(new Uri($"/book/pay/{visit.Id}", UriKind.Relative));
        stripe.Requests.ShouldHaveSingleItem().AmountMinor.ShouldBe(500);
    }

    [Fact]
    public async Task The_app_still_books_with_the_code_whatever_the_deposit()
    {
        await AskEverybodyAsync(25m);
        await SetClientDepositAsync(await CreateClientAsync(_studio.Id, "Olivia", "Brown", Phone), 100m);
        using var app = factory.ClientFor(HostA);
        var request = new { Parts = new[] { new { ServiceId = _serviceId, Staff = _annaId.ToString() } }, Start = InstantPattern.ExtendedIso.Format(At(10, 0)), FirstName = "Olivia", LastName = "Brown", Phone, MarketingConsent = false };
        var started = await (await app.PostAsJsonAsync("/api/v1/booking/start", request)).Content.ReadFromJsonAsync<StartBookingResponse>();

        var answer = await app.PostAsJsonAsync($"/api/v1/booking/verify/{started!.VerificationId}", new VerifyRequest(factory.Sms.LastCodeFor(PhoneE164)!));

        (await answer.Content.ReadFromJsonAsync<VerifyResponse>()).ShouldNotBeNull().Outcome.ShouldBe(VerifyOutcomes.Booked);
        (await AppointmentsAsync(_studio.Id)).ShouldHaveSingleItem().DepositAmount.ShouldBe(20m);
    }

    private Task AskEverybodyAsync(decimal percent) => SaveSettingsAsync(_studio.Id, s => s.DefaultDepositPercent = percent);

    /// <summary>The one button of the signed-in step; returns where it led.</summary>
    private async Task<string> ConfirmAsync(HttpClient client, string page, Instant start)
    {
        page.ShouldContain("data-testid=\"submit-confirm\"");
        var fields = new Dictionary<string, string> { ["Start"] = InstantPattern.ExtendedIso.Format(start), ["StaffMemberId"] = _annaId.ToString() };
        var booked = await PostAsync(client, $"/book/{_serviceId}/confirm", fields, page);
        booked.StatusCode.ShouldBe(HttpStatusCode.Redirect, await booked.Content.ReadAsStringAsync());
        return booked.Headers.Location.ShouldNotBeNull().OriginalString;
    }

    /// <summary>Signs in by the code that this host's own sender carried.</summary>
    private static async Task SignInOnAsync(WebApplicationFactory<Program> host, HttpClient client, string details)
    {
        var form = await GetAsync(client, $"/my-bookings/sign-in?return={Uri.EscapeDataString(details)}");
        var asked = await PostAsync(client, "/my-bookings/sign-in", new() { ["Phone"] = Phone, ["return"] = details }, form);
        var codePath = asked.Headers.Location.ShouldNotBeNull().OriginalString;
        var entered = await PostAsync(client, codePath.Split('?')[0], new() { ["Code"] = SmsOf(host).LastCodeFor(PhoneE164)!, ["return"] = details }, await GetAsync(client, codePath));
        entered.StatusCode.ShouldBe(HttpStatusCode.Redirect);
    }
}