using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using NodaTime.Text;
using Salon.Core.Booking;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Booking;

/// <summary>
/// "Get started" (ADR 0153): the email address and its code come before the form. A client the salon knows by that
/// address only confirms; a new one gives name and number once and is not asked for a second code. What a page answers
/// before the code never tells whether the address is known, and a proven address never opens another client's card.
/// </summary>
public partial class PublicBookingTests
{
    private const string ProvenCookie = "salon.email";

    [Fact]
    public async Task While_the_flag_is_off_the_form_comes_first_and_the_pages_do_not_exist()
    {
        await using var host = TextCodesOff();
        using var client = ClientOf(host, HostA);

        (await GetAsync(client, DetailsPath(At(10, 0), _annaId))).ShouldContain("name=\"FirstName\"");
        (await client.GetAsync(new Uri($"/book/{_serviceId}/start", UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_new_client_proves_the_address_fills_in_the_form_once_and_is_booked_without_a_second_code()
    {
        await using var host = GetStartedOn();
        using var client = ClientOf(host, HostA);

        var proved = await ProveAsync(host, client, OliviaEmail);

        proved.StatusCode.ShouldBe(HttpStatusCode.Redirect, await proved.Content.ReadAsStringAsync());
        proved.Headers.Location!.OriginalString.ShouldBe(DetailsPath(At(10, 0), _annaId), "back to the step, with the chosen time");
        LiveCookies(proved, ClientCookie).ShouldBeEmpty("there is no card to sign in yet");
        var form = await GetAsync(client, DetailsPath(At(10, 0), _annaId));
        form.ShouldContain("name=\"FirstName\"");
        form.ShouldContain("data-testid=\"proven-email\"");
        form.ShouldNotContain("name=\"Email\"");

        // Whatever a form posts as the address, the proven one counts.
        var fields = Fields(At(10, 0), _annaId);
        fields["Email"] = "forged@example.com";
        var booked = await PostAsync(client, $"/book/{_serviceId}/details", fields, form);

        booked.StatusCode.ShouldBe(HttpStatusCode.Redirect, await booked.Content.ReadAsStringAsync());
        var appointment = (await AppointmentsAsync(_studio.Id)).ShouldHaveSingleItem();
        booked.Headers.Location!.OriginalString.ShouldBe($"/book/done/{appointment.Id}");
        var card = (await ClientsAsync(_studio.Id)).ShouldHaveSingleItem();
        (card.Id, card.Phone, card.Email).ShouldBe((appointment.ClientId, PhoneE164, OliviaEmail));
        LiveCookies(booked, ClientCookie).ShouldNotBeEmpty("signed in: next time one button");
        LiveCookies(booked, ProvenCookie).ShouldBeEmpty("the proof is spent");
        EmailsOf(host).Messages.Count(m => m.Subject == "Your Studio 20 booking code").ShouldBe(1, "one code for the whole booking");
        SmsOf(host).Messages.ShouldBeEmpty();
        (await GetAsync(client, DetailsPath(At(12, 0), _annaId))).ShouldContain("data-testid=\"submit-confirm\"");
    }

    [Fact]
    public async Task A_client_the_salon_knows_is_signed_in_by_the_code_and_only_confirms()
    {
        var cardId = await CardAsync("Olivia", "Brown", Phone, OliviaEmail);
        await using var host = GetStartedOn();
        using var client = ClientOf(host, HostA);

        var proved = await ProveAsync(host, client, " Olivia@Example.com ");

        LiveCookies(proved, ClientCookie).ShouldNotBeEmpty();
        LiveCookies(proved, ProvenCookie).ShouldBeEmpty();
        var step = await GetAsync(client, DetailsPath(At(10, 0), _annaId));
        step.ShouldContain("data-testid=\"signed-in-name\">Olivia Brown<");
        step.ShouldContain("We'll email the confirmation to o•••@example.com.");
        step.ShouldNotContain("name=\"Phone\"");
        var booked = await PostAsync(client, $"/book/{_serviceId}/confirm", new()
        {
            ["Start"] = InstantPattern.ExtendedIso.Format(At(10, 0)),
            ["StaffMemberId"] = _annaId.ToString(),
        }, step);
        booked.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await AppointmentsAsync(_studio.Id)).ShouldHaveSingleItem().ClientId.ShouldBe(cardId);
        SmsOf(host).Messages.ShouldBeEmpty();
    }

    [Fact]
    public async Task Before_the_code_a_known_and_an_unknown_address_get_the_same_answer()
    {
        await CardAsync("Olivia", "Brown", Phone, OliviaEmail);
        await using var host = GetStartedOn();
        using var known = ClientOf(host, HostA);
        using var unknown = ClientOf(host, HostA);

        var first = await GetAsync(known, await AskAsync(known, OliviaEmail));
        var second = await GetAsync(unknown, await AskAsync(unknown, "o.nobody@example.com"));

        const string sent = "We've emailed a 6-digit code to o•••@example.com.";
        first.ShouldContain(sent);
        second.ShouldContain(sent);
        first.ShouldNotContain("Olivia");
        first.ShouldNotContain(OliviaEmail);
    }

    [Fact]
    public async Task A_number_on_another_card_still_needs_a_text_and_that_card_then_keeps_the_proven_address()
    {
        // The salon's own client from before, known by number only.
        var cardId = await CardAsync("Olivia", "Brown", Phone, null!);
        await using var host = GetStartedOn();
        using var client = ClientOf(host, HostA);
        await ProveAsync(host, client, OliviaEmail);

        var asked = await PostAsync(client, $"/book/{_serviceId}/details", Fields(At(10, 0), _annaId), await GetAsync(client, DetailsPath(At(10, 0), _annaId)));

        var verifyPath = asked.Headers.Location!.OriginalString;
        verifyPath.ShouldStartWith("/book/verify/");
        LiveCookies(asked, ClientCookie).ShouldBeEmpty("a proven address does not open the card of a number");
        (await AppointmentsAsync(_studio.Id)).ShouldBeEmpty();
        var booked = await PostCodeAsync(client, verifyPath, SmsOf(host).LastCodeFor(PhoneE164)!);

        booked.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        LiveCookies(booked, ClientCookie).ShouldNotBeEmpty();
        var card = (await ClientsAsync(_studio.Id)).ShouldHaveSingleItem();
        (card.Id, card.Email).ShouldBe((cardId, OliviaEmail), "both were proven, so next time an email is enough");
    }

    [Fact]
    public async Task An_address_the_card_already_has_is_never_replaced()
    {
        await CardAsync("Olivia", "Brown", Phone, "olivia.home@example.com");
        await using var host = GetStartedOn();
        using var client = ClientOf(host, HostA);
        await ProveAsync(host, client, OliviaEmail);
        var asked = await PostAsync(client, $"/book/{_serviceId}/details", Fields(At(10, 0), _annaId), await GetAsync(client, DetailsPath(At(10, 0), _annaId)));

        await PostCodeAsync(client, asked.Headers.Location!.OriginalString, SmsOf(host).LastCodeFor(PhoneE164)!);

        (await ClientsAsync(_studio.Id)).ShouldHaveSingleItem().Email.ShouldBe("olivia.home@example.com");
    }

    [Fact]
    public async Task A_wrong_code_proves_nothing_and_the_fifth_ends_it()
    {
        await using var host = GetStartedOn();
        using var client = ClientOf(host, HostA);
        var codePath = await AskAsync(client, OliviaEmail);
        var right = CodeIn(EmailsOf(host).Messages.ShouldHaveSingleItem().TextBody!);
        var wrong = right == "111111" ? "222222" : "111111";

        for (var attempt = 1; attempt <= PhoneVerificationRules.MaxAttempts; attempt++)
        {
            var refused = await PostStartCodeAsync(client, codePath, wrong);
            refused.StatusCode.ShouldBe(HttpStatusCode.OK);
            LiveCookies(refused, ProvenCookie).ShouldBeEmpty();
        }

        var tooLate = await PostStartCodeAsync(client, codePath, right);
        tooLate.StatusCode.ShouldBe(HttpStatusCode.OK, "the code is dead, even the right one");
        LiveCookies(tooLate, ProvenCookie).ShouldBeEmpty();
        (await client.GetAsync(new Uri(DetailsPath(At(10, 0), _annaId), UriKind.Relative))).Headers.Location!.OriginalString.ShouldStartWith($"/book/{_serviceId}/start?return=");
    }

    [Fact]
    public async Task A_code_works_once_and_only_in_its_own_salon()
    {
        await CardAsync("Olivia", "Brown", Phone, OliviaEmail);
        await using var host = GetStartedOn();
        using var client = ClientOf(host, HostA);
        var codePath = await AskAsync(client, OliviaEmail);
        var code = CodeIn(EmailsOf(host).Messages.ShouldHaveSingleItem().TextBody!);
        using var elsewhere = ClientOf(host, HostB);
        (await elsewhere.GetAsync(new Uri(codePath, UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        using var thief = ClientOf(host, HostA);
        var theirPage = await GetAsync(thief, codePath);
        await PostStartCodeAsync(client, codePath, code);

        var again = await PostAsync(thief, PathOf(codePath), new() { ["Code"] = code, ["return"] = DetailsPath(At(10, 0), _annaId) }, theirPage);

        again.StatusCode.ShouldBe(HttpStatusCode.OK);
        LiveCookies(again, ClientCookie).ShouldBeEmpty("a spent code signs nobody in");
        LiveCookies(again, ProvenCookie).ShouldBeEmpty();
    }

    [Fact]
    public async Task Something_that_is_no_address_is_asked_for_again_and_a_fourth_code_in_an_hour_is_refused()
    {
        await using var host = GetStartedOn();
        using var client = ClientOf(host, HostA);

        (await HtmlOfAsync(await PostEmailAsync(client, "olivia"))).ShouldContain("data-testid=\"get-started-form\"");
        (await HtmlOfAsync(await PostEmailAsync(client, " "))).ShouldContain("data-testid=\"get-started-form\"");
        EmailsOf(host).Messages.ShouldBeEmpty();
        for (var i = 0; i < PhoneVerificationRules.MaxCodesPerPhone; i++)
        {
            await AskAsync(client, OliviaEmail);
        }

        (await HtmlOfAsync(await PostEmailAsync(client, OliviaEmail))).ShouldContain("We have already sent several codes to this email address. Please wait an hour and try again.");
        EmailsOf(host).Messages.Count.ShouldBe(PhoneVerificationRules.MaxCodesPerPhone);
    }

    [Theory]
    [InlineData("https://evil.example/book")]
    [InlineData("//evil.example/book")]
    [InlineData("/admin")]
    [InlineData("/book/verify/x")]
    public async Task The_way_back_is_only_ever_the_step_it_came_from(string returnPath)
    {
        await using var host = GetStartedOn();
        using var client = ClientOf(host, HostA);

        var page = await GetAsync(client, $"/book/{_serviceId}/start?return={Uri.EscapeDataString(returnPath)}");

        page.ShouldContain($"name=\"return\" value=\"/book/{_serviceId}\"");
    }

    [Fact]
    public async Task Another_email_forgets_the_proven_one()
    {
        await using var host = GetStartedOn();
        using var client = ClientOf(host, HostA);
        await ProveAsync(host, client, OliviaEmail);

        (await GetAsync(client, StartPath + "&change=true")).ShouldContain("data-testid=\"get-started-form\"");

        (await client.GetAsync(new Uri(DetailsPath(At(10, 0), _annaId), UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.Redirect, "asked again");
    }

    private string StartPath => $"/book/{_serviceId}/start?return={Uri.EscapeDataString(DetailsPath(At(10, 0), _annaId))}";

    private WebApplicationFactory<Program> GetStartedOn()
        => factory.WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Features:TextCodes"] = "false",
            ["Features:TextSignIn"] = "false",
            ["Features:GetStarted"] = "true",
        })));

    /// <summary>From the chosen time: the step sends the client to the email page, and the address is posted there.</summary>
    private async Task<HttpResponseMessage> PostEmailAsync(HttpClient client, string email)
    {
        var details = DetailsPath(At(10, 0), _annaId);
        var step = await client.GetAsync(new Uri(details, UriKind.Relative));
        step.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe(StartPath);
        return await PostAsync(client, $"/book/{_serviceId}/start", new() { ["Email"] = email, ["return"] = details }, await GetAsync(client, StartPath));
    }

    private async Task<string> AskAsync(HttpClient client, string email)
    {
        var response = await PostEmailAsync(client, email);
        response.StatusCode.ShouldBe(HttpStatusCode.Redirect, await response.Content.ReadAsStringAsync());
        return response.Headers.Location!.OriginalString;
    }

    private async Task<HttpResponseMessage> PostStartCodeAsync(HttpClient client, string codePath, string code)
        => await PostAsync(client, PathOf(codePath), new() { ["Code"] = code, ["return"] = DetailsPath(At(10, 0), _annaId) }, await GetAsync(client, StartPath));

    private async Task<HttpResponseMessage> ProveAsync(WebApplicationFactory<Program> host, HttpClient client, string email)
    {
        var codePath = await AskAsync(client, email);
        return await PostStartCodeAsync(client, codePath, CodeIn(EmailsOf(host).Messages[^1].TextBody!));
    }

    private static string PathOf(string address) => address.Split('?')[0];

    private static async Task<string> HtmlOfAsync(HttpResponseMessage response) => WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
}