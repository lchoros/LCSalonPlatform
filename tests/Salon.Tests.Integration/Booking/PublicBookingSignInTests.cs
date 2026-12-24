using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NodaTime.Text;
using Salon.Core.Appointments;
using Salon.Data;
using Salon.Services.Appointments;
using Salon.Services.Clients;
using Salon.Tests.Integration.Infrastructure;
using Salon.Web.Framework.Booking;

namespace Salon.Tests.Integration.Booking;

/// <summary>
/// Signing in on the booking's last step (ADR 0102): the step offers the sign-in and takes the client back to what
/// they chose; a signed-in client is shown who the booking is for and books with one button, without typing and
/// without a code; a first booking's code signs the client in; signing out ends it on every device; and nothing but
/// a code that was right in this very request ever starts a sign-in.
/// </summary>
public partial class PublicBookingTests
{
    private const string ClientCookie = "salon.client";
    private const string MaskedPhone = "+44•••••••123";

    [Fact]
    public async Task The_last_step_offers_the_sign_in_and_a_signed_in_client_books_with_one_button_and_no_code()
    {
        var olivia = await CreateClientAsync(_studio.Id, "Olivia", "Brown", Phone);
        using var client = factory.ClientFor(HostA);
        var details = DetailsPath(At(10, 0), _annaId);

        // Not signed in: the form as ever, and the offer with the way back to this very step.
        var before = await GetAsync(client, details);
        before.ShouldContain("data-testid=\"sign-in-offer\"");
        before.ShouldContain($"href=\"/my-bookings/sign-in?return={Uri.EscapeDataString(details)}\"");
        before.ShouldContain("name=\"FirstName\"");
        before.ShouldNotContain("data-testid=\"signed-in\"");

        var entered = await SignInFromAsync(client, details, Phone, PhoneE164, stay: false);

        entered.Headers.Location!.OriginalString.ShouldBe(details, "back to the step, with the time that was chosen");
        var cookies = SetCookies(entered, ClientCookie);
        cookies.Count.ShouldBe(2, "one for the client's own pages, one for the booking flow");
        cookies.ShouldContain(c => c.Contains("path=/my-bookings", StringComparison.OrdinalIgnoreCase));
        cookies.ShouldContain(c => c.Contains("path=/book;", StringComparison.OrdinalIgnoreCase));
        cookies.ShouldAllBe(c => c.Contains("httponly", StringComparison.OrdinalIgnoreCase) && c.Contains("secure", StringComparison.OrdinalIgnoreCase) && !c.Contains("expires=", StringComparison.OrdinalIgnoreCase));

        // Signed in: who the booking is for, and nothing to type.
        var response = await client.GetAsync(new Uri(details, UriKind.Relative));
        response.Headers.CacheControl.ShouldNotBeNull().NoStore.ShouldBeTrue("the page shows a name");
        var page = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
        page.ShouldContain("data-testid=\"signed-in-name\">Olivia Brown<");
        page.ShouldContain($"We'll text the confirmation to {MaskedPhone}.");
        page.ShouldNotContain("7700900123", Case.Sensitive, "the number is masked");
        page.ShouldNotContain("name=\"FirstName\"");
        page.ShouldNotContain("name=\"Phone\"");
        page.ShouldNotContain("data-testid=\"sign-in-offer\"");
        page.ShouldContain("data-testid=\"marketing-consent\"", Case.Sensitive, "the card has not agreed yet, so the tick is asked");
        page.ShouldContain("data-testid=\"submit-confirm\"");

        factory.Sms.Clear();
        var booked = await PostAsync(client, $"/book/{_serviceId}/confirm", new()
        {
            ["Start"] = InstantPattern.ExtendedIso.Format(At(10, 0)),
            ["StaffMemberId"] = _annaId.ToString(),
            ["MarketingConsent"] = "true",
        }, page);

        booked.StatusCode.ShouldBe(HttpStatusCode.Redirect, await booked.Content.ReadAsStringAsync());
        var appointment = (await AppointmentsAsync(_studio.Id)).ShouldHaveSingleItem();
        booked.Headers.Location!.OriginalString.ShouldBe($"/book/done/{appointment.Id}");
        appointment.ClientId.ShouldBe(olivia);
        appointment.StaffMemberId.ShouldBe(_annaId);
        appointment.Start.ShouldBe(At(10, 0));
        appointment.Source.ShouldBe(AppointmentSource.Online);
        appointment.PublicToken.ShouldNotBeNull();
        factory.Sms.Messages.ShouldBeEmpty("no code is sent to a client who is signed in");
        (await VerificationsAsync(_studio.Id)).ShouldHaveSingleItem("the sign-in's row and no other");
        (await ClientsAsync(_studio.Id)).ShouldHaveSingleItem("the card that signed in, not a second one");

        // The tick was recorded with its wording, and is not asked a second time.
        var card = (await ClientsAsync(_studio.Id)).Single();
        card.MarketingConsent.ShouldBeTrue();
        card.MarketingConsentWording.ShouldNotBeNull().ShouldContain("Studio 20");
        var again = await GetAsync(client, DetailsPath(At(11, 0), _annaId));
        again.ShouldContain("data-testid=\"signed-in-name\">Olivia Brown<", Case.Sensitive, "recording the tick does not end the sign-in");
        again.ShouldNotContain("data-testid=\"marketing-consent\"");
    }

    [Fact]
    public async Task A_time_that_went_meanwhile_is_said_on_the_signed_in_step()
    {
        await CreateClientAsync(_studio.Id, "Olivia", "Brown", Phone);
        using var client = factory.ClientFor(HostA);
        var details = DetailsPath(At(10, 0), _annaId);
        await SignInFromAsync(client, details, Phone, PhoneE164, stay: false);
        var fields = new Dictionary<string, string> { ["Start"] = InstantPattern.ExtendedIso.Format(At(10, 0)), ["StaffMemberId"] = _annaId.ToString() };
        var page = await GetAsync(client, details);
        var maya = await CreateClientAsync(_studio.Id, "Maya", "Green", "07700 900456");
        await using (var scope = factory.CreateTenantScope(_studio.Id))
        {
            await scope.ServiceProvider.GetRequiredService<IBookingService>()
                .BookVisitAsync(new BookVisitRequest(maya, _annaId, [_serviceId], At(10, 0), AppointmentSource.Online));
        }

        var second = await PostAsync(client, $"/book/{_serviceId}/confirm", new(fields), page);

        second.StatusCode.ShouldBe(HttpStatusCode.OK);
        var html = WebUtility.HtmlDecode(await second.Content.ReadAsStringAsync());
        html.ShouldContain("data-testid=\"slot-taken\"");
        html.ShouldContain("data-testid=\"signed-in-name\">Olivia Brown<");
        (await AppointmentsAsync(_studio.Id)).ShouldHaveSingleItem();
    }

    [Fact]
    public async Task A_first_booking_s_code_signs_the_client_in_and_the_tick_decides_for_how_long()
    {
        using var client = factory.ClientFor(HostA);
        var verifyPath = await StartAsync(client, Fields(At(10, 0)));
        var verifyPage = await GetAsync(client, verifyPath);
        verifyPage.ShouldContain("data-testid=\"stay-signed-in\"");
        verifyPage.ShouldContain("Keep me signed in on this device");

        // Ticked: the cookie outlives the browser, for ninety days from the code.
        var booked = await PostAsync(client, verifyPath, new() { ["Code"] = factory.Sms.LastCodeFor(PhoneE164)!, ["StaySignedIn"] = "true" }, verifyPage);

        booked.StatusCode.ShouldBe(HttpStatusCode.Redirect, await booked.Content.ReadAsStringAsync());
        var cookies = SetCookies(booked, ClientCookie);
        cookies.Count.ShouldBe(2);
        cookies.ShouldAllBe(c => c.Contains("expires=", StringComparison.OrdinalIgnoreCase));
        var expires = DateTimeOffset.Parse(ExpiresPattern().Match(cookies[0]).Groups["date"].Value, System.Globalization.CultureInfo.InvariantCulture);
        (expires - DateTimeOffset.UtcNow).TotalDays.ShouldBeInRange(89.9, 90.1);

        // Next time: no form, the name from the card as the desk would read it.
        var next = await GetAsync(client, DetailsPath(At(11, 0), null));
        next.ShouldContain("data-testid=\"signed-in-name\">Olivia Brown<");
        next.ShouldNotContain("name=\"FirstName\"");

        // Unticked, on another device: signed in until the browser closes, as ADR 0083 has it.
        using var other = factory.ClientFor(HostA);
        var otherPath = await StartAsync(other, Fields(At(12, 0)));
        var plain = await PostCodeAsync(other, otherPath, factory.Sms.LastCodeFor(PhoneE164)!);
        plain.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        SetCookies(plain, ClientCookie).ShouldAllBe(c => !c.Contains("expires=", StringComparison.OrdinalIgnoreCase));
        SetCookies(plain, ClientCookie).Count.ShouldBe(2);

        // The address of a code page that has already booked signs nobody in, whatever is posted to it.
        using var stranger = factory.ClientFor(HostA);
        var token = await GetAsync(stranger, DetailsPath(At(13, 0), null));
        var replay = await PostAsync(stranger, verifyPath, new() { ["Code"] = "000000", ["StaySignedIn"] = "true" }, token);
        replay.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        replay.Headers.Location!.OriginalString.ShouldStartWith("/book/done/");
        SetCookies(replay, ClientCookie).ShouldBeEmpty();
        (await GetAsync(stranger, DetailsPath(At(13, 0), null))).ShouldNotContain("data-testid=\"signed-in\"");
    }

    [Fact]
    public async Task A_booking_made_without_a_code_signs_nobody_in()
    {
        await SaveSettingsAsync(_studio.Id, s => s.RequireSmsVerification = false);
        using var client = factory.ClientFor(HostA);

        var booked = await PostDetailsAsync(client, Fields(At(10, 0)));

        booked.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        booked.Headers.Location!.OriginalString.ShouldStartWith("/book/done/");
        SetCookies(booked, ClientCookie).ShouldBeEmpty("nobody proved the number");
        (await GetAsync(client, DetailsPath(At(11, 0), null))).ShouldNotContain("data-testid=\"signed-in\"");
    }

    [Fact]
    public async Task Not_you_signs_out_on_every_device_and_leaves_nothing_of_the_person_before()
    {
        await CreateClientAsync(_studio.Id, "Olivia", "Brown", Phone);
        using var client = factory.ClientFor(HostA);
        var details = DetailsPath(At(10, 0), null);
        // The device also remembers what was typed last time (ADR 0014); "not you" must clear that too.
        await PostDetailsAsync(client, Fields(At(9, 0)));
        var entered = await SignInFromAsync(client, details, Phone, PhoneE164, stay: true);
        var copy = SetCookies(entered, ClientCookie).First(c => c.Contains("path=/book;", StringComparison.OrdinalIgnoreCase)).Split(';')[0];
        var page = await GetAsync(client, details);
        page.ShouldContain("data-testid=\"signed-in-not-you\"");

        var left = await PostAsync(client, "/my-bookings/sign-out", new() { ["return"] = details }, page);

        left.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        left.Headers.Location!.OriginalString.ShouldBe(details);
        SetCookies(left, ClientCookie).Count.ShouldBe(2);
        SetCookies(left, ClientCookie).ShouldAllBe(c => c.StartsWith(ClientCookie + "=;", StringComparison.Ordinal));
        SetCookies(left, ReturningClientCookie.CookieName).ShouldHaveSingleItem().ShouldStartWith(ReturningClientCookie.CookieName + "=;");
        var after = await GetAsync(client, details);
        after.ShouldNotContain("data-testid=\"signed-in\"");
        after.ShouldNotContain("Olivia", Case.Sensitive, "neither the card's name nor what the device remembered");
        after.ShouldContain("name=\"FirstName\"");

        // A copy of the cookie taken before the sign-out opens nothing and books nothing.
        using var thief = factory.ClientFor(HostA);
        thief.DefaultRequestHeaders.Add("Cookie", copy);
        var stolen = await GetAsync(thief, details);
        stolen.ShouldNotContain("data-testid=\"signed-in\"");
        var attempt = await PostAsync(thief, $"/book/{_serviceId}/confirm", new() { ["Start"] = InstantPattern.ExtendedIso.Format(At(10, 0)) }, stolen);
        attempt.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        attempt.Headers.Location!.OriginalString.ShouldBe(details);
        (await AppointmentsAsync(_studio.Id)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Another_number_on_the_card_ends_the_sign_in_and_a_note_from_the_desk_does_not()
    {
        var olivia = await CreateClientAsync(_studio.Id, "Olivia", "Brown", Phone);
        using var client = factory.ClientFor(HostA);
        var details = DetailsPath(At(10, 0), null);
        await SignInFromAsync(client, details, Phone, PhoneE164, stay: true);

        await UpdateCardAsync(olivia, Phone, "Likes a quiet chair");
        (await GetAsync(client, details)).ShouldContain("data-testid=\"signed-in-name\">Olivia Brown<", Case.Sensitive, "the number is still the one that was proven");

        await UpdateCardAsync(olivia, "07700 900789", "Likes a quiet chair");
        var changed = await client.GetAsync(new Uri(details, UriKind.Relative));
        WebUtility.HtmlDecode(await changed.Content.ReadAsStringAsync()).ShouldNotContain("data-testid=\"signed-in\"");
        SetCookies(changed, ClientCookie).ShouldAllBe(c => c.StartsWith(ClientCookie + "=;", StringComparison.Ordinal));
        SetCookies(changed, ClientCookie).Count.ShouldBe(2, "the dead cookie is taken away");
    }

    [Fact]
    public async Task A_sign_in_stays_inside_its_salon_and_does_nothing_while_the_flag_is_off()
    {
        await CreateClientAsync(_studio.Id, "Olivia", "Brown", Phone);
        using var client = factory.ClientFor(HostA);
        var details = DetailsPath(At(10, 0), null);
        var entered = await SignInFromAsync(client, details, Phone, PhoneE164, stay: true);
        var cookie = SetCookies(entered, ClientCookie).First(c => c.Contains("path=/book;", StringComparison.OrdinalIgnoreCase)).Split(';')[0];

        // Another salon's host reads its own pages only.
        var (_, _, polishService) = await SeedSalonAsync(_polish.Id);
        using var polish = factory.ClientFor(HostB);
        polish.DefaultRequestHeaders.Add("Cookie", cookie);
        var abroad = await GetAsync(polish, $"/book/{polishService}/details?start={Uri.EscapeDataString(InstantPattern.ExtendedIso.Format(At(10, 0)))}");
        abroad.ShouldNotContain("data-testid=\"signed-in\"");
        abroad.ShouldNotContain("Olivia");

        // Flag off: no offer, no tick, the cookie is not read, and the one-button address books nothing.
        using var off = factory.WithWebHostBuilder(b => b.ConfigureAppConfiguration(c =>
            c.AddInMemoryCollection(new Dictionary<string, string?> { ["Features:ClientPortal"] = "false" })));
        using var visitor = off.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri($"https://{HostA}") });
        visitor.DefaultRequestHeaders.Accept.ParseAdd("text/html,application/xhtml+xml");
        visitor.DefaultRequestHeaders.Add("Cookie", cookie);
        var plain = await GetAsync(visitor, details);
        plain.ShouldNotContain("data-testid=\"sign-in-offer\"");
        plain.ShouldNotContain("data-testid=\"signed-in\"");
        plain.ShouldContain("name=\"FirstName\"");
        var attempt = await PostAsync(visitor, $"/book/{_serviceId}/confirm", new() { ["Start"] = InstantPattern.ExtendedIso.Format(At(10, 0)) }, plain);
        attempt.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        attempt.Headers.Location!.OriginalString.ShouldBe(details);
        (await AppointmentsAsync(_studio.Id)).ShouldBeEmpty();
        var verifyPath = (await PostAsync(visitor, $"/book/{_serviceId}/details", Fields(At(10, 0)), plain)).Headers.Location!.OriginalString;
        var verifyPage = await GetAsync(visitor, verifyPath);
        verifyPage.ShouldNotContain("data-testid=\"stay-signed-in\"");
        var sms = off.Services.GetRequiredService<RecordingSmsSender>();
        var booked = await PostAsync(visitor, verifyPath, new() { ["Code"] = sms.LastCodeFor(PhoneE164)!, ["StaySignedIn"] = "true" }, verifyPage);
        booked.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        SetCookies(booked, ClientCookie).ShouldBeEmpty("with the flag off a right code books and signs nobody in");
    }

    [Theory]
    [InlineData("https://evil.example/book")]
    [InlineData("//evil.example/book")]
    [InlineData("/admin")]
    [InlineData("/book/../admin")]
    [InlineData("/bookings")]
    public async Task A_way_back_that_is_not_inside_the_booking_flow_is_ignored(string wayBack)
    {
        await CreateClientAsync(_studio.Id, "Olivia", "Brown", Phone);
        using var client = factory.ClientFor(HostA);

        var form = await GetAsync(client, $"/my-bookings/sign-in?return={Uri.EscapeDataString(wayBack)}");
        form.ShouldNotContain("name=\"return\"");
        var asked = await PostAsync(client, "/my-bookings/sign-in", new() { ["Phone"] = Phone, ["return"] = wayBack }, form);
        var codePath = asked.Headers.Location!.OriginalString;
        codePath.ShouldNotContain("return=");
        var codePage = await GetAsync(client, codePath);
        var entered = await PostAsync(client, codePath, new() { ["Code"] = factory.Sms.LastCodeFor(PhoneE164)!, ["return"] = wayBack }, codePage);

        entered.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        entered.Headers.Location!.OriginalString.ShouldBe("/my-bookings");
    }

    /// <summary>Signs in through the offer on the last step: the number, the code, and the response that leads back.</summary>
    private async Task<HttpResponseMessage> SignInFromAsync(HttpClient client, string details, string phone, string phoneE164, bool stay)
    {
        var signInPath = $"/my-bookings/sign-in?return={Uri.EscapeDataString(details)}";
        var form = await GetAsync(client, signInPath);
        form.ShouldContain("data-testid=\"portal-sign-in-booking\"");
        var asked = await PostAsync(client, "/my-bookings/sign-in", new() { ["Phone"] = phone, ["return"] = details }, form);
        asked.StatusCode.ShouldBe(HttpStatusCode.Redirect, await asked.Content.ReadAsStringAsync());
        var codePath = asked.Headers.Location!.OriginalString;
        codePath.ShouldEndWith($"?return={Uri.EscapeDataString(details)}");
        var codePage = await GetAsync(client, codePath);
        codePage.ShouldContain("Continue to my booking");
        var fields = new Dictionary<string, string> { ["Code"] = factory.Sms.LastCodeFor(phoneE164).ShouldNotBeNull(), ["return"] = details };
        if (stay)
        {
            fields["StaySignedIn"] = "true";
        }

        var entered = await PostAsync(client, codePath.Split('?')[0], fields, codePage);
        entered.StatusCode.ShouldBe(HttpStatusCode.Redirect, await entered.Content.ReadAsStringAsync());
        return entered;
    }

    private async Task UpdateCardAsync(Guid clientId, string phone, string notes)
    {
        await using var scope = factory.CreateTenantScope(_studio.Id);
        await scope.ServiceProvider.GetRequiredService<IClientService>().UpdateDetailsAsync(clientId, "Olivia", "Brown", phone, null, notes);
    }

    /// <summary>Every Set-Cookie line of the response for <paramref name="name"/>.</summary>
    private static List<string> SetCookies(HttpResponseMessage response, string name)
        => response.Headers.TryGetValues("Set-Cookie", out var values)
            ? [.. values.Where(v => v.StartsWith(name + "=", StringComparison.Ordinal))]
            : [];

    [System.Text.RegularExpressions.GeneratedRegex("expires=(?<date>[^;]+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex ExpiresPattern();
}