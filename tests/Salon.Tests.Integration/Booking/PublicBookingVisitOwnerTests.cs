using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Salon.Core.Appointments;
using Salon.Core.Booking;
using Salon.Data;
using Salon.Services.ClientPortal;
using Salon.Services.Clients;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Booking;

/// <summary>
/// Changing or cancelling needs the visit's own client to be signed in (ADR 0154). The link alone shows nothing and
/// changes nothing; a code sent to the contact on the card signs them in and brings them back.
/// </summary>
public partial class PublicBookingTests
{
    private const string SophieEmail = "sophie@example.com";
    private const string SophiePhone = "+447700900456";

    [Theory]
    [InlineData("cancel")]
    [InlineData("change")]
    public async Task The_link_alone_shows_nothing_about_the_visit_and_changes_nothing(string page)
    {
        var (visit, token) = await SophiesVisitAsync();
        await using var host = TextCodesOff();
        using var stranger = ClientOf(host, HostA);
        var path = $"/book/{page}/{token}";

        var opened = await stranger.GetAsync(new Uri(path, UriKind.Relative));

        opened.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        opened.Headers.Location!.OriginalString.ShouldBe(MinePath(token, path));
        ShouldBePrivate(opened);
        var ask = await GetAsync(stranger, MinePath(token, path));
        ask.ShouldContain("s•••@example.com");
        foreach (var secret in new[] { SophieEmail, "Sophie", "Smith", "900456", "Anna", ">Cut<", "10:00" })
        {
            ask.ShouldNotContain(secret);
        }

        EmailsOf(host).Messages.ShouldBeEmpty("opening a link, as a mail scanner does, sends no code");

        // Straight at the button, with a valid form token from another page.
        var form = await GetAsync(stranger, DetailsPath(At(10, 30), _annaId));
        var posted = await PostAsync(stranger, path, new() { ["Start"] = Iso(At(12, 0)), ["StaffMemberId"] = _annaId.ToString() }, form);
        posted.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        posted.Headers.Location!.OriginalString.ShouldBe(MinePath(token, path));
        var untouched = (await AppointmentsAsync(_studio.Id)).Single(a => a.Id == visit);
        (untouched.Status, untouched.Start).ShouldBe((AppointmentStatus.Booked, At(10, 0)));
    }

    [Fact]
    public async Task The_code_sent_to_the_cards_address_signs_the_client_in_and_back_to_cancel()
    {
        var (visit, token) = await SophiesVisitAsync();
        await using var host = TextCodesOff();
        using var client = ClientOf(host, HostA);

        var proved = await ProveVisitAsync(host, client, token, $"/book/cancel/{token}");

        proved.StatusCode.ShouldBe(HttpStatusCode.Redirect, await proved.Content.ReadAsStringAsync());
        proved.Headers.Location!.OriginalString.ShouldBe($"/book/cancel/{token}");
        LiveCookies(proved, ClientCookie).ShouldNotBeEmpty();
        EmailsOf(host).Messages.ShouldHaveSingleItem().To.ShouldBe(SophieEmail);
        SmsOf(host).Messages.ShouldBeEmpty("a text costs the salon money");
        var response = await client.GetAsync(new Uri($"/book/cancel/{token}", UriKind.Relative));
        ShouldBePrivate(response);
        var page = await HtmlOfAsync(response);
        page.ShouldContain("Anna");
        (await HtmlOfAsync(await PostAsync(client, $"/book/cancel/{token}", [], page))).ShouldContain("Your appointment has been cancelled.");
        (await AppointmentsAsync(_studio.Id)).Single(a => a.Id == visit).Status.ShouldBe(AppointmentStatus.CancelledByClient);
    }

    [Fact]
    public async Task Signed_in_once_the_client_also_changes_the_time_and_keeps_the_day_they_were_looking_at()
    {
        var (visit, token) = await SophiesVisitAsync();
        await using var host = TextCodesOff();
        using var client = ClientOf(host, HostA);
        var looking = $"/book/change/{token}?date={Iso(_day)}&staff=any";

        (await ProveVisitAsync(host, client, token, looking)).Headers.Location!.OriginalString.ShouldBe(looking);

        var moved = await HtmlOfAsync(await PostChangeAsync(client, $"/book/change/{token}", At(12, 0), _annaId, await GetAsync(client, looking)));
        moved.ShouldContain("data-testid=\"change-result\"");
        (await AppointmentsAsync(_studio.Id)).Single(a => a.Id == visit).Start.ShouldBe(At(12, 0));
        EmailsOf(host).Messages.Count.ShouldBe(1, "one code, not one for every page");
    }

    [Fact]
    public async Task Only_the_visits_own_client_sees_its_money_and_asks_for_it_back()
    {
        var (visit, token) = await SophiesVisitAsync();
        await SavePolicyAsync(_studio.Id, hours: 336, latePercent: 0, noShowPercent: 0);
        await using (var scope = factory.CreateTenantScope(_studio.Id))
        {
            await scope.ServiceProvider.GetRequiredService<Salon.Services.Payments.IClientAccountService>().RecordDepositAsync(visit, 8m, Core.Payments.PaymentMethod.Cash, null);
        }

        await using var host = TextCodesOff();
        using var sophie = ClientOf(host, HostA);
        await ProveVisitAsync(host, sophie, token);
        var page = await HtmlOfAsync(await PostAsync(sophie, $"/book/cancel/{token}", [], await GetAsync(sophie, $"/book/cancel/{token}")));
        page.ShouldContain("data-testid=\"ask-money-back-form\"");

        // A stranger with the link reads nothing and asks for nothing.
        using var stranger = ClientOf(host, HostA);
        var form = await GetAsync(stranger, DetailsPath(At(10, 30), _annaId));
        var ask = $"/book/cancel/{token}/money-back";
        (await PostAsync(stranger, ask, new() { ["reason"] = "Mine" }, form)).Headers.Location!.OriginalString.ShouldBe(MinePath(token, ask));
        (await RequestsAsync()).ShouldBe(0);
        (await GetAsync(stranger, MinePath(token, ask))).ShouldNotContain("8.00");

        // Her own list leads to the form, and then says that she asked.
        var list = await GetAsync(sophie, "/my-bookings");
        list.ShouldContain("This visit was cancelled late, so the salon decides whether you get £8.00 back.");
        list.ShouldContain($"<a href=\"/book/cancel/{token}\" data-testid=\"portal-money-ask\"");
        await PostAsync(sophie, ask, new() { ["reason"] = "Ill child" }, page);
        (await RequestsAsync()).ShouldBe(1);
        var after = await GetAsync(sophie, "/my-bookings");
        after.ShouldContain("You asked for £8.00 back on ");
        after.ShouldNotContain("data-testid=\"portal-money-ask\"");

        async Task<int> RequestsAsync()
        {
            await using var scope = factory.CreateTenantScope(_studio.Id);
            return await scope.ServiceProvider.GetRequiredService<SalonDbContext>().MoneyBackRequests.CountAsync();
        }
    }

    [Fact]
    public async Task A_client_with_no_address_gets_the_code_by_text()
    {
        var (_, token) = await SophiesVisitAsync(email: null);
        await using var host = TextCodesOff();
        using var client = ClientOf(host, HostA);
        var ask = await GetAsync(client, MinePath(token));
        ask.ShouldContain(PhoneNumber.Mask(SophiePhone));

        var codePath = await AskForVisitCodeAsync(client, token);
        var proved = await PostVisitCodeAsync(client, codePath, SmsOf(host).LastCodeFor(SophiePhone)!);

        LiveCookies(proved, ClientCookie).ShouldNotBeEmpty();
        EmailsOf(host).Messages.ShouldBeEmpty();
        (await GetAsync(client, $"/book/cancel/{token}")).ShouldContain("data-testid=\"cancel-form\"");
    }

    [Fact]
    public async Task A_client_with_an_address_and_no_number_can_still_manage_the_visit()
    {
        var (_, token) = await SophiesVisitAsync(phone: null);
        await using var host = TextCodesOff();
        using var client = ClientOf(host, HostA);

        await ProveVisitAsync(host, client, token);

        (await GetAsync(client, $"/book/cancel/{token}")).ShouldContain("data-testid=\"cancel-form\"");
    }

    [Fact]
    public async Task A_card_with_no_contact_at_all_sends_the_visitor_to_the_salon()
    {
        var (_, token) = await SophiesVisitAsync(phone: null, email: null);
        await using var host = TextCodesOff();
        using var client = ClientOf(host, HostA);

        var ask = await GetAsync(client, MinePath(token));

        ask.ShouldContain("data-testid=\"owner-no-contact\"");
        ask.ShouldNotContain("data-testid=\"owner-form\"");
        var form = await GetAsync(client, DetailsPath(At(10, 30), _annaId));
        (await PostAsync(client, $"/book/mine/{token}", [], form)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await VerificationsAsync(_studio.Id)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Somebody_else_who_is_signed_in_cannot_open_it_and_is_told_why()
    {
        var (visit, token) = await SophiesVisitAsync();
        await CardAsync("Olivia", "Brown", Phone, OliviaEmail);
        await using var host = GetStartedOn();
        using var olivia = ClientOf(host, HostA);
        await ProveAsync(host, olivia, OliviaEmail);

        var opened = await olivia.GetAsync(new Uri($"/book/cancel/{token}", UriKind.Relative));

        opened.Headers.Location!.OriginalString.ShouldBe(MinePath(token));
        var ask = await GetAsync(olivia, MinePath(token));
        ask.ShouldContain("data-testid=\"owner-other-client\"");
        var posted = await PostAsync(olivia, $"/book/cancel/{token}", [], ask);
        posted.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await AppointmentsAsync(_studio.Id)).Single(a => a.Id == visit).Status.ShouldBe(AppointmentStatus.Booked);

        // A shared device: Sophie proves it is hers and takes over the sign-in.
        await ProveVisitAsync(host, olivia, token);
        (await GetAsync(olivia, $"/book/cancel/{token}")).ShouldContain("data-testid=\"cancel-form\"");
    }

    [Fact]
    public async Task A_wrong_code_opens_nothing_and_the_fifth_ends_it()
    {
        var (_, token) = await SophiesVisitAsync();
        await using var host = TextCodesOff();
        using var client = ClientOf(host, HostA);
        var codePath = await AskForVisitCodeAsync(client, token);
        var right = CodeIn(EmailsOf(host).Messages.ShouldHaveSingleItem().TextBody!);
        var wrong = right == "111111" ? "222222" : "111111";
        (await HtmlOfAsync(await PostVisitCodeAsync(client, codePath, "12"))).ShouldContain("data-testid=\"owner-code-form\"");

        for (var attempt = 1; attempt <= PhoneVerificationRules.MaxAttempts; attempt++)
        {
            var refused = await PostVisitCodeAsync(client, codePath, wrong);
            refused.StatusCode.ShouldBe(HttpStatusCode.OK);
            LiveCookies(refused, ClientCookie).ShouldBeEmpty();
        }

        LiveCookies(await PostVisitCodeAsync(client, codePath, right), ClientCookie).ShouldBeEmpty("the code is dead, even the right one");
    }

    [Fact]
    public async Task A_code_is_spent_once_and_the_button_pressed_twice_does_no_harm()
    {
        var (_, token) = await SophiesVisitAsync();
        await using var host = TextCodesOff();
        using var client = ClientOf(host, HostA);
        using var thief = ClientOf(host, HostA);
        var codePath = await AskForVisitCodeAsync(client, token);
        var code = CodeIn(EmailsOf(host).Messages.ShouldHaveSingleItem().TextBody!);
        await PostVisitCodeAsync(client, codePath, code);

        var again = await PostVisitCodeAsync(client, codePath, code);
        var theirs = await PostVisitCodeAsync(thief, codePath, code);

        again.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe($"/book/cancel/{token}");
        theirs.StatusCode.ShouldBe(HttpStatusCode.OK);
        LiveCookies(theirs, ClientCookie).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_code_belongs_to_one_visit_and_one_salon()
    {
        var (_, token) = await SophiesVisitAsync();
        var olivia = await CardAsync("Olivia", "Brown", Phone, OliviaEmail);
        var oliviasToken = await TokenOfAsync(await BookAtTheDeskAsync(olivia, _annaId, At(14, 0)));
        await using var host = TextCodesOff();
        using var client = ClientOf(host, HostA);
        var codePath = await AskForVisitCodeAsync(client, token);
        var id = PathOf(codePath).Split('/')[^1];
        var code = CodeIn(EmailsOf(host).Messages.ShouldHaveSingleItem().TextBody!);
        var form = await GetAsync(client, MinePath(token));

        var crossed = await PostAsync(client, $"/book/mine/{oliviasToken}/{id}", new() { ["Code"] = code }, form);

        crossed.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        LiveCookies(crossed, ClientCookie).ShouldBeEmpty();
        using var elsewhere = ClientOf(host, HostB);
        (await elsewhere.GetAsync(new Uri(codePath, UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        var foreign = await GetAsync(elsewhere, $"/book/cancel/{token}");
        foreign.ShouldNotContain("Anna");
        foreign.ShouldNotContain("•••");
        (await PostVisitCodeAsync(client, codePath, code)).StatusCode.ShouldBe(HttpStatusCode.Redirect, "nobody's try spent it");
    }

    [Fact]
    public async Task A_fourth_code_to_one_address_in_an_hour_is_refused()
    {
        var (_, token) = await SophiesVisitAsync();
        await using var host = TextCodesOff();
        using var client = ClientOf(host, HostA);
        for (var i = 0; i < PhoneVerificationRules.MaxCodesPerPhone; i++)
        {
            await AskForVisitCodeAsync(client, token);
        }

        var refused = await PostAsync(client, $"/book/mine/{token}", [], await GetAsync(client, MinePath(token)));

        (await HtmlOfAsync(refused)).ShouldContain("We have already sent several codes to this email address. Please wait an hour and try again.");
        EmailsOf(host).Messages.Count.ShouldBe(PhoneVerificationRules.MaxCodesPerPhone);
    }

    [Fact]
    public async Task A_visit_that_is_cancelled_or_over_says_so_without_a_code_or_its_details()
    {
        var (cancelled, cancelledToken) = await SophiesVisitAsync();
        await SetVisitAsync(cancelled, AppointmentStatus.CancelledBySalon, At(10, 0));
        await using var host = TextCodesOff();
        using var client = ClientOf(host, HostA);

        var page = await GetAsync(client, MinePath(cancelledToken));

        page.ShouldContain("This appointment has already been cancelled or has taken place.");
        page.ShouldNotContain("data-testid=\"owner-form\"");
        page.ShouldNotContain("Anna");
        page.ShouldNotContain("•••");
        await SetVisitAsync(cancelled, AppointmentStatus.Booked, SystemClock.Instance.GetCurrentInstant() - Duration.FromMinutes(5));
        (await GetAsync(client, MinePath(cancelledToken))).ShouldContain("This appointment has already started");
    }

    [Fact]
    public async Task A_code_opens_nothing_once_the_cards_contact_has_changed()
    {
        var (_, token) = await SophiesVisitAsync();
        await using var host = TextCodesOff();
        using var client = ClientOf(host, HostA);
        var codePath = await AskForVisitCodeAsync(client, token);
        var code = CodeIn(EmailsOf(host).Messages.ShouldHaveSingleItem().TextBody!);
        await SetEmailAsync((await ClientsAsync(_studio.Id)).ShouldHaveSingleItem().Id, "sophie.new@example.com");

        var late = await PostVisitCodeAsync(client, codePath, code);

        late.StatusCode.ShouldBe(HttpStatusCode.OK);
        LiveCookies(late, ClientCookie).ShouldBeEmpty();
    }

    [Fact]
    public async Task Signing_out_everywhere_closes_the_pages_again()
    {
        var (_, token) = await SophiesVisitAsync();
        await using var host = TextCodesOff();
        using var client = ClientOf(host, HostA);
        await ProveVisitAsync(host, client, token);
        await using (var scope = factory.CreateTenantScope(_studio.Id))
        {
            await scope.ServiceProvider.GetRequiredService<IClientPortalService>().SignOutEverywhereAsync((await ClientsAsync(_studio.Id)).ShouldHaveSingleItem().Id);
        }

        (await client.GetAsync(new Uri($"/book/cancel/{token}", UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.Redirect);
    }

    [Fact]
    public async Task Two_cards_of_one_person_joined_by_the_salon_still_open_with_the_kept_card()
    {
        var (_, token) = await SophiesVisitAsync();
        var duplicate = (await ClientsAsync(_studio.Id)).ShouldHaveSingleItem().Id;
        var kept = await CardAsync("Sophie", "Smith-Jones", Phone, OliviaEmail);
        await using (var scope = factory.CreateTenantScope(_studio.Id))
        {
            await scope.ServiceProvider.GetRequiredService<IClientService>().MergeAsync(kept, duplicate, null);
        }

        await using var host = TextCodesOff();
        using var client = ClientOf(host, HostA);

        await ProveVisitAsync(host, client, token);

        EmailsOf(host).Messages.ShouldHaveSingleItem().To.ShouldBe(OliviaEmail);
        (await GetAsync(client, $"/book/cancel/{token}")).ShouldContain("data-testid=\"cancel-form\"");
    }

    [Theory]
    [InlineData("https://evil.example/")]
    [InlineData("//evil.example/book")]
    [InlineData("/admin")]
    [InlineData("/book")]
    [InlineData("/book/cancel/AAAAAAAAAAAAAAAAAAAAAA")]
    public async Task The_way_back_is_only_ever_this_visits_own_page(string returnPath)
    {
        var (_, token) = await SophiesVisitAsync();
        await using var host = TextCodesOff();
        using var client = ClientOf(host, HostA);

        var page = await GetAsync(client, MinePath(token, returnPath));

        page.ShouldContain($"name=\"return\" value=\"/book/cancel/{token}\"");
    }

    [Fact]
    public async Task A_link_nobody_was_given_explains_itself_and_sends_no_code()
    {
        await using var host = TextCodesOff();
        using var client = ClientOf(host, HostA);
        var bogus = new string('A', PublicBookingToken.Length);

        (await GetAsync(client, $"/book/cancel/{bogus}")).ShouldContain("This link is not valid or has already been used.");
        (await GetAsync(client, MinePath(bogus))).ShouldContain("This link is not valid or has already been used.");
    }

    [Fact]
    public async Task While_sign_in_is_switched_off_the_link_works_as_it_did()
    {
        var (_, token) = await SophiesVisitAsync();
        await using var host = factory.WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, c) =>
            c.AddInMemoryCollection(new Dictionary<string, string?> { ["Features:ClientPortal"] = "false" })));
        using var client = ClientOf(host, HostA);

        (await GetAsync(client, $"/book/cancel/{token}")).ShouldContain("data-testid=\"cancel-form\"");
        (await client.GetAsync(new Uri(MinePath(token), UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    private static string MinePath(string token, string? back = null) => $"/book/mine/{token}?return={Uri.EscapeDataString(back ?? $"/book/cancel/{token}")}";

    private static string Iso(Instant instant) => NodaTime.Text.InstantPattern.ExtendedIso.Format(instant);

    private static void ShouldBePrivate(HttpResponseMessage response)
    {
        response.Headers.CacheControl.ShouldNotBeNull().NoStore.ShouldBeTrue();
        response.Headers.GetValues("Referrer-Policy").ShouldHaveSingleItem().ShouldBe("no-referrer");
    }

    /// <summary>A visit booked at the desk for a client who has never signed in anywhere, at ten with Anna.</summary>
    private async Task<(Guid Visit, string Token)> SophiesVisitAsync(string? phone = SophiePhone, string? email = SophieEmail)
    {
        Guid card;
        await using (var scope = factory.CreateTenantScope(_studio.Id))
        {
            var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
            var now = SystemClock.Instance.GetCurrentInstant();
            var client = new Core.Clients.Client { FirstName = "Sophie", LastName = "Smith", Phone = phone, Email = email, CreatedAt = now, UpdatedAt = now };
            db.Clients.Add(client);
            await db.SaveChangesAsync();
            card = client.Id;
        }

        var visit = await BookAtTheDeskAsync(card, _annaId, At(10, 0));
        return (visit, await TokenOfAsync(visit));
    }

    private async Task<string> TokenOfAsync(Guid visit) => (await AppointmentsAsync(_studio.Id)).Single(a => a.Id == visit).PublicToken.ShouldNotBeNull();

    private async Task SetVisitAsync(Guid visit, AppointmentStatus status, Instant start)
    {
        await using var scope = factory.CreateTenantScope(_studio.Id);
        await scope.ServiceProvider.GetRequiredService<SalonDbContext>().Appointments
            .Where(a => a.Id == visit)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.Status, status).SetProperty(a => a.Start, start).SetProperty(a => a.End, start + Duration.FromMinutes(30)));
    }

    /// <summary>Presses "Send me a code" and returns the page the code is typed on.</summary>
    private static async Task<string> AskForVisitCodeAsync(HttpClient client, string token, string? back = null)
    {
        back ??= $"/book/cancel/{token}";
        var ask = await GetAsync(client, MinePath(token, back));
        ask.ShouldContain("data-testid=\"owner-form\"");
        var sent = await PostAsync(client, $"/book/mine/{token}", new() { ["return"] = back }, ask);
        sent.StatusCode.ShouldBe(HttpStatusCode.Redirect, await sent.Content.ReadAsStringAsync());
        return sent.Headers.Location!.OriginalString;
    }

    /// <summary>The form token comes from another page, so a code can also be sent after its own page has moved on.</summary>
    private async Task<HttpResponseMessage> PostVisitCodeAsync(HttpClient client, string codePath, string code)
    {
        var back = Uri.UnescapeDataString(codePath.Split("return=")[1]);
        return await PostAsync(client, PathOf(codePath), new() { ["Code"] = code, ["return"] = back }, await GetAsync(client, DetailsPath(At(10, 30), _annaId)));
    }

    private async Task<HttpResponseMessage> ProveVisitAsync(WebApplicationFactory<Program> host, HttpClient client, string token, string? back = null)
        => await PostVisitCodeAsync(client, await AskForVisitCodeAsync(client, token, back), CodeIn(EmailsOf(host).Messages[^1].TextBody!));
}