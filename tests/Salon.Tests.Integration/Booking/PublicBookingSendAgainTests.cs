using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Salon.Core.Booking;
using Salon.Data;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Booking;

/// <summary>
/// "Send again" on the code pages of a booking (ADR 0166): the same page and the same attempt with one more code. An
/// earlier code still works while it is valid, the wrong tries of all of them are counted together, and neither the wait
/// nor the hourly limit can be got round.
/// </summary>
public partial class PublicBookingTests
{
    private const string TooSoon = "Please wait";
    private const string SentAgain = "We've sent a new code.";
    private const string NoMoreCodes = "We can't send another code for now.";
    private static readonly Duration AMinute = Duration.FromSeconds(61);

    [Fact]
    public async Task A_code_that_is_slow_can_be_sent_again_and_whichever_arrives_first_books_once()
    {
        await using var host = TextCodesOff();
        using var client = ClientOf(host, HostA);
        var verifyPath = await StartAsync(client, Fields(At(10, 0), _annaId));
        (await GetAsync(client, verifyPath)).ShouldContain("data-testid=\"send-again\"");

        (await AgainAsync(client, verifyPath)).ShouldContain(TooSoon);
        EmailsOf(host).Messages.Count.ShouldBe(1, "the server decides, not the button");

        await factory.LetTimePassAsync(_studio.Id, AMinute);
        var page = await AgainAsync(client, verifyPath);

        page.ShouldContain(SentAgain);
        page.ShouldContain("We've emailed a 6-digit code to o•••@example.com.");
        page.ShouldNotContain(OliviaEmail);
        EmailsOf(host).Messages.Select(m => m.To).ShouldBe([OliviaEmail, OliviaEmail]);
        var booked = await PostCodeAsync(client, verifyPath, CodeIn(EmailsOf(host).Messages[0].TextBody!));
        booked.StatusCode.ShouldBe(HttpStatusCode.Redirect, await booked.Content.ReadAsStringAsync());
        var appointment = (await AppointmentsAsync(_studio.Id)).ShouldHaveSingleItem();
        booked.Headers.Location!.OriginalString.ShouldBe($"/book/done/{appointment.Id}");

        // The other code, and the button, after the booking: nothing more happens.
        var other = await PostAsync(client, verifyPath, new() { ["Code"] = CodeIn(EmailsOf(host).Messages[1].TextBody!) }, page);
        other.Headers.Location!.OriginalString.ShouldBe($"/book/done/{appointment.Id}");
        await factory.LetTimePassAsync(_studio.Id, AMinute);
        (await PostAsync(client, verifyPath + "/again", [], page)).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await AppointmentsAsync(_studio.Id)).Count.ShouldBe(1);
        EmailsOf(host).Messages.Count(m => m.Subject == "Your Studio 20 booking code").ShouldBe(2);
    }

    [Fact]
    public async Task Another_code_never_buys_more_tries()
    {
        await using var host = TextCodesOff();
        using var client = ClientOf(host, HostA);
        var verifyPath = await StartAsync(client, Fields(At(10, 0), _annaId));
        for (var i = 0; i < 3; i++)
        {
            await PostCodeAsync(client, verifyPath, WrongFor(host));
        }

        await factory.LetTimePassAsync(_studio.Id, AMinute);
        var page = await AgainAsync(client, verifyPath);

        (await HtmlOfAsync(await PostCodeAsync(client, verifyPath, WrongFor(host)))).ShouldContain("You have 1 attempt left.");
        (await HtmlOfAsync(await PostCodeAsync(client, verifyPath, WrongFor(host)))).ShouldContain("Too many wrong codes.");
        foreach (var email in EmailsOf(host).Messages.ToList())
        {
            var refused = await PostAsync(client, verifyPath, new() { ["Code"] = CodeIn(email.TextBody!) }, page);
            refused.StatusCode.ShouldBe(HttpStatusCode.OK, "every code of the attempt is dead, the right ones too");
        }

        await factory.LetTimePassAsync(_studio.Id, AMinute);
        await PostAsync(client, verifyPath + "/again", [], page);
        EmailsOf(host).Messages.Count.ShouldBe(2, "a dead attempt is not brought back to life");
        (await AppointmentsAsync(_studio.Id)).ShouldBeEmpty();
    }

    [Fact]
    public async Task After_three_codes_in_an_hour_the_page_says_so_kindly_and_sends_no_more()
    {
        await using var host = TextCodesOff();
        using var client = ClientOf(host, HostA);
        var verifyPath = await StartAsync(client, Fields(At(10, 0), _annaId));
        var page = string.Empty;
        for (var i = 0; i < 2; i++)
        {
            await factory.LetTimePassAsync(_studio.Id, AMinute);
            page = await AgainAsync(client, verifyPath);
        }

        page.ShouldContain(NoMoreCodes);
        page.ShouldNotContain("data-testid=\"send-again\"");
        page.ShouldContain("data-testid=\"verify-form\"", Case.Sensitive, "the codes already sent still work");
        await factory.LetTimePassAsync(_studio.Id, AMinute);
        (await HtmlOfAsync(await client.GetAsync((await PostAsync(client, verifyPath + "/again", [], page)).Headers.Location))).ShouldContain(NoMoreCodes);
        EmailsOf(host).Messages.Count.ShouldBe(PhoneVerificationRules.MaxCodesPerPhone);

        // The limit counts every code of the hour: starting afresh is refused too.
        (await HtmlOfAsync(await PostDetailsAsync(client, Fields(At(10, 0), _annaId)))).ShouldContain("We have already sent several codes to this email address.");
        await PostCodeAsync(client, verifyPath, CodeIn(EmailsOf(host).Messages[^1].TextBody!));
        (await AppointmentsAsync(_studio.Id)).Count.ShouldBe(1);
    }

    [Fact]
    public async Task Codes_somebody_else_asked_for_show_only_when_the_button_is_pressed()
    {
        await using var host = TextCodesOff();
        using var client = ClientOf(host, HostA);
        await StartAsync(client, Fields(At(10, 0), _annaId));
        await StartAsync(client, Fields(At(10, 0), _annaId));
        var verifyPath = await StartAsync(client, Fields(At(10, 0), _annaId));
        (await GetAsync(client, verifyPath)).ShouldNotContain(NoMoreCodes);
        await factory.LetTimePassAsync(_studio.Id, AMinute);

        (await AgainAsync(client, verifyPath)).ShouldContain(NoMoreCodes);

        EmailsOf(host).Messages.Count.ShouldBe(PhoneVerificationRules.MaxCodesPerPhone);
    }

    [Fact]
    public async Task An_expired_page_sends_a_new_code_and_the_expired_one_stays_expired()
    {
        await using var host = TextCodesOff();
        using var client = ClientOf(host, HostA);
        var verifyPath = await StartAsync(client, Fields(At(10, 0), _annaId));
        await factory.LetTimePassAsync(_studio.Id, PhoneVerificationRules.Lifetime);
        var expired = await GetAsync(client, verifyPath);
        expired.ShouldContain("This code has expired.");
        expired.ShouldContain("data-testid=\"send-again\"");

        await AgainAsync(client, verifyPath, expired);

        var old = CodeIn(EmailsOf(host).Messages[0].TextBody!);
        (await HtmlOfAsync(await PostCodeAsync(client, verifyPath, old))).ShouldContain("You have 4 attempts left.");
        (await PostCodeAsync(client, verifyPath, CodeIn(EmailsOf(host).Messages[1].TextBody!))).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await AppointmentsAsync(_studio.Id)).ShouldHaveSingleItem().Start.ShouldBe(At(10, 0), "nothing had to be typed again");
    }

    [Fact]
    public async Task The_button_pressed_twice_at_once_sends_one_code_and_wrong_codes_at_once_are_all_counted()
    {
        await using var host = TextCodesOff();
        using var client = ClientOf(host, HostA);
        var verifyPath = await StartAsync(client, Fields(At(10, 0), _annaId));
        await factory.LetTimePassAsync(_studio.Id, AMinute);
        var page = await GetAsync(client, verifyPath);

        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => PostAsync(client, verifyPath + "/again", [], page)));

        EmailsOf(host).Messages.Count.ShouldBe(2);
        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => PostAsync(client, verifyPath, new() { ["Code"] = WrongFor(host) }, page)));
        (await GetAsync(client, verifyPath)).ShouldNotContain("data-testid=\"verify-form\"");
    }

    [Fact]
    public async Task Sending_again_keeps_the_tick_belongs_to_one_salon_and_counts_as_a_request_for_a_code()
    {
        await using var host = factory.WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Features:TextCodes"] = "false",
            ["PublicBooking:SmsCodeRateLimit:PermitLimit"] = "3",
        })));
        using var client = ClientOf(host, HostA);
        using var elsewhere = ClientOf(host, HostB);
        var verifyPath = await StartAsync(client, Fields(At(10, 0), _annaId));
        var page = await GetAsync(client, verifyPath);
        page.ShouldContain("value=\"true\" checked=\"checked\"");

        (await AgainAsync(client, verifyPath, page)).ShouldNotContain("checked=\"checked\"", Case.Sensitive, "the tick was taken off before the button was pressed");

        var theirs = await GetAsync(elsewhere, "/book");
        (await elsewhere.PostAsync(new Uri(verifyPath + "/again", UriKind.Relative), new FormUrlEncodedContent([]))).StatusCode.ShouldBeOneOf(HttpStatusCode.NotFound, HttpStatusCode.BadRequest);
        theirs.ShouldNotContain("send-again");
        (await PostAsync(client, verifyPath + "/again", [], page)).StatusCode.ShouldBe(HttpStatusCode.TooManyRequests, "so many posts from one network address");
    }

    [Fact]
    public async Task A_texted_code_is_texted_again_and_never_emailed()
    {
        await CreateClientAsync(_studio.Id, "Olivia", "Brown", PhoneE164);
        await using var host = TextCodesOff();
        using var client = ClientOf(host, HostA);
        var verifyPath = await StartAsync(client, Fields(At(10, 0), _annaId));
        await factory.LetTimePassAsync(_studio.Id, AMinute);

        await AgainAsync(client, verifyPath);

        SmsOf(host).Messages.Select(m => m.ToE164).ShouldBe([PhoneE164, PhoneE164]);
        EmailsOf(host).Messages.ShouldBeEmpty();
        (await PostCodeAsync(client, verifyPath, CodeIn(SmsOf(host).Messages[0].Body))).StatusCode.ShouldBe(HttpStatusCode.Redirect);
    }

    [Fact]
    public async Task Get_started_sends_again_alike_for_a_known_and_an_unknown_address_and_keeps_the_way_back()
    {
        await CardAsync("Olivia", "Brown", Phone, OliviaEmail);
        await using var host = GetStartedOn();
        using var known = ClientOf(host, HostA);
        using var unknown = ClientOf(host, HostA);
        var knownPath = await AskAsync(known, OliviaEmail);
        var unknownPath = await AskAsync(unknown, "o.nobody@example.com");
        await factory.LetTimePassAsync(_studio.Id, AMinute);

        var first = await AgainAsync(known, knownPath, back: DetailsPath(At(10, 0), _annaId));
        var second = await AgainAsync(unknown, unknownPath, back: DetailsPath(At(10, 0), _annaId));

        foreach (var page in new[] { first, second })
        {
            page.ShouldContain(SentAgain);
            page.ShouldContain("We've emailed a 6-digit code to o•••@example.com.");
            page.ShouldContain($"name=\"return\" value=\"{DetailsPath(At(10, 0), _annaId)}\"");
            page.ShouldNotContain("Olivia");
        }

        EmailsOf(host).Messages.Count.ShouldBe(4);
        var proved = await PostStartCodeAsync(known, knownPath, CodeIn(EmailsOf(host).Messages.First(m => m.To == OliviaEmail).TextBody!));
        LiveCookies(proved, ClientCookie).ShouldNotBeEmpty("the earlier code proves the same address");
        proved.Headers.Location!.OriginalString.ShouldBe(DetailsPath(At(10, 0), _annaId));
    }

    [Fact]
    public async Task The_owner_of_a_visit_gets_another_code_but_never_at_a_contact_the_card_no_longer_has()
    {
        var (_, token) = await SophiesVisitAsync();
        await using var host = TextCodesOff();
        using var client = ClientOf(host, HostA);
        var back = $"/book/change/{token}";
        var codePath = await AskForVisitCodeAsync(client, token, back);
        await factory.LetTimePassAsync(_studio.Id, AMinute);

        var page = await AgainAsync(client, codePath, back: back);

        page.ShouldContain(SentAgain);
        page.ShouldContain($"name=\"return\" value=\"{back}\"");
        page.ShouldNotContain(SophieEmail);
        EmailsOf(host).Messages.Select(m => m.To).ShouldBe([SophieEmail, SophieEmail]);

        await using (var scope = factory.CreateTenantScope(_studio.Id))
        {
            await scope.ServiceProvider.GetRequiredService<SalonDbContext>().Clients.ExecuteUpdateAsync(s => s.SetProperty(c => c.Email, "sophie.new@example.com"));
        }

        await factory.LetTimePassAsync(_studio.Id, AMinute);
        var asked = await PostAsync(client, PathOf(codePath) + "/again", new() { ["return"] = back }, page);
        asked.Headers.Location!.OriginalString.ShouldBe(MinePath(token, back), "asked from the start, where the page names the new contact");
        EmailsOf(host).Messages.Count.ShouldBe(2);
    }

    /// <summary>Presses "Send again" as the form would, with the tick taken off, and answers with the page the client lands on.</summary>
    private static async Task<string> AgainAsync(HttpClient client, string codePath, string? page = null, string? back = null)
    {
        page ??= await GetAsync(client, codePath);
        var fields = new Dictionary<string, string>();
        if (back is not null)
        {
            fields["return"] = back;
        }

        var response = await PostAsync(client, PathOf(codePath) + "/again", fields, page);
        response.StatusCode.ShouldBe(HttpStatusCode.Redirect, await response.Content.ReadAsStringAsync());
        PathOf(response.Headers.Location!.OriginalString).ShouldBe(PathOf(codePath), "the same page, so nothing is lost");
        return await GetAsync(client, response.Headers.Location!.OriginalString);
    }

    /// <summary>Six digits that were in none of the emails.</summary>
    private static string WrongFor(WebApplicationFactory<Program> host)
    {
        var sent = EmailsOf(host).Messages.Select(m => CodeIn(m.TextBody!)).ToList();
        return Enumerable.Range(100_000, 10).Select(i => i.ToString(System.Globalization.CultureInfo.InvariantCulture)).First(c => !sent.Contains(c));
    }
}