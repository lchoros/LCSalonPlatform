using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NodaTime.Text;
using Salon.Services.Clients;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Booking;

/// <summary>
/// Signing in from a booking by email (ADR 0140). The 6-digit code by text still confirms a booking: a number is harder
/// to make up than an address. Signing in is by the emailed link (ADR 0113), which costs nothing however often it is
/// used, and brings the client back to the step they left, signed in, to book in one tap. The text-code sign-in stays
/// in the code but is closed unless <c>Features:TextSignIn</c> opens it; the test host opens it for the older tests,
/// so these close it as a salon has it by default.
/// </summary>
public partial class PublicBookingTests
{
    private const string OliviaEmail = "olivia@example.com";

    [Fact]
    public async Task Without_text_sign_in_the_last_step_offers_the_emailed_link_and_the_code_still_comes_by_text()
    {
        await using var host = TextSignInOff();
        using var client = ClientOf(host, HostA);
        var details = DetailsPath(At(10, 0), _annaId);

        var page = await GetAsync(client, details);

        page.ShouldContain("data-testid=\"sign-in-offer\"");
        page.ShouldContain($"href=\"/my-bookings/link?return={Uri.EscapeDataString(details)}\" class=\"btn btn-compact btn-secondary shrink-0\" data-testid=\"sign-in-link\"");
        page.ShouldContain("Sign in with your email address and skip this form. We email you a link: no password, no code.");
        page.ShouldNotContain("we text you a code");
        page.ShouldContain("We'll text a 6-digit code to this number to confirm your booking.", Case.Sensitive, "the booking is still confirmed by text");
    }

    [Fact]
    public async Task Without_text_sign_in_its_pages_are_closed_and_its_link_is_not_offered()
    {
        await using var host = TextSignInOff();
        using var client = ClientOf(host, HostA);

        (await client.GetAsync(new Uri("/my-bookings/sign-in", UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await client.GetAsync(new Uri($"/my-bookings/code/{Guid.NewGuid()}", UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await GetAsync(client, "/my-bookings/link")).ShouldNotContain("data-testid=\"portal-text-code\"");

        // The same pages with text sign-in on, as the older tests have them.
        using var texting = factory.ClientFor(HostA);
        (await texting.GetAsync(new Uri("/my-bookings/sign-in", UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await GetAsync(texting, "/my-bookings/link")).ShouldContain("data-testid=\"portal-text-code\"");
        (await GetAsync(texting, DetailsPath(At(10, 0), _annaId))).ShouldContain($"href=\"/my-bookings/sign-in?return={Uri.EscapeDataString(DetailsPath(At(10, 0), _annaId))}\"");
    }

    [Fact]
    public async Task A_client_signed_in_by_the_emailed_link_comes_back_to_the_step_and_books_with_one_button()
    {
        var olivia = await CardAsync("Olivia", "Brown", Phone, OliviaEmail);
        await using var host = TextSignInOff();
        using var client = ClientOf(host, HostA);
        var details = DetailsPath(At(10, 0), _annaId);
        var ask = "/my-bookings/link?return=" + Uri.EscapeDataString(details);

        var form = await GetAsync(client, ask);
        form.ShouldContain($"href=\"{details}\" data-testid=\"portal-back-to-booking\"");
        var asked = await PostAsync(client, "/my-bookings/link", new() { ["EmailOrPhone"] = OliviaEmail, ["ReturnPath"] = details }, form);

        asked.Headers.Location!.OriginalString.ShouldBe(ask, "the page keeps the way back after the link went");
        var email = EmailsOf(host).Messages.ShouldHaveSingleItem();
        email.To.ShouldBe(OliviaEmail);
        var found = LinkWithReturn().Match(email.TextBody.ShouldNotBeNull());
        found.Success.ShouldBeTrue(email.TextBody);
        var link = new Uri(found.Value);
        SmsOf(host).Messages.ShouldBeEmpty("signing in never costs a text");

        using var device = ClientOf(host, HostA);
        var opened = await device.GetAsync(new Uri(link.PathAndQuery, UriKind.Relative));
        opened.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        opened.Headers.Location!.OriginalString.ShouldBe(details, "back to the step, with the time that was chosen");
        LiveCookies(opened, ClientCookie).Count.ShouldBe(2, "one for the client's own pages, one for the booking flow");

        var step = await GetAsync(device, details);
        step.ShouldContain("data-testid=\"signed-in-name\">Olivia Brown<");
        step.ShouldNotContain("name=\"Phone\"");
        var booked = await PostAsync(device, $"/book/{_serviceId}/confirm", new()
        {
            ["Start"] = InstantPattern.ExtendedIso.Format(At(10, 0)),
            ["StaffMemberId"] = _annaId.ToString(),
        }, step);

        booked.StatusCode.ShouldBe(HttpStatusCode.Redirect, await booked.Content.ReadAsStringAsync());
        var appointment = (await AppointmentsAsync(_studio.Id)).ShouldHaveSingleItem();
        booked.Headers.Location!.OriginalString.ShouldBe($"/book/done/{appointment.Id}");
        appointment.ClientId.ShouldBe(olivia);
        (await VerificationsAsync(_studio.Id)).ShouldBeEmpty("a signed-in client books without a code");
        SmsOf(host).Messages.ShouldBeEmpty("no code is texted to a client who is signed in");
    }

    [Fact]
    public async Task A_new_address_on_a_card_ends_the_sign_ins_it_proved()
    {
        var cardId = await CardAsync("Olivia", "Brown", Phone, OliviaEmail);
        await using var scope = factory.CreateTenantScope(_studio.Id);
        var clients = scope.ServiceProvider.GetRequiredService<IClientService>();

        await clients.UpdateDetailsAsync(cardId, "Olivia", "Brown", Phone, "olivia.new@example.com", null);

        (await ClientsAsync(_studio.Id)).ShouldHaveSingleItem().SessionsValidFrom.ShouldNotBeNull("the emailed link proved the old address (ADR 0113, ADR 0140)");
    }

    private WebApplicationFactory<Program> TextSignInOff()
        => factory.WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?> { ["Features:TextSignIn"] = "false" })));

    private static HttpClient ClientOf(WebApplicationFactory<Program> host, string hostName)
    {
        var client = host.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri($"https://{hostName}") });
        client.DefaultRequestHeaders.Accept.ParseAdd("text/html,application/xhtml+xml");
        return client;
    }

    private static RecordingEmailSender EmailsOf(WebApplicationFactory<Program> host) => host.Services.GetRequiredService<RecordingEmailSender>();

    private static RecordingSmsSender SmsOf(WebApplicationFactory<Program> host) => host.Services.GetRequiredService<RecordingSmsSender>();

    private static List<string> LiveCookies(HttpResponseMessage response, string name)
        => response.Headers.TryGetValues("Set-Cookie", out var values)
            ? [.. values.Where(v => v.StartsWith(name + "=", StringComparison.Ordinal) && !v.StartsWith(name + "=;", StringComparison.Ordinal))]
            : [];

    private async Task<Guid> CardAsync(string firstName, string lastName, string phone, string email)
    {
        await using var scope = factory.CreateTenantScope(_studio.Id);
        return await scope.ServiceProvider.GetRequiredService<IClientService>().CreateAsync(new CreateClientRequest(firstName, lastName, phone, email));
    }

    [GeneratedRegex(@"https?://[^\s""<]+/my-bookings/link/[A-Za-z0-9_-]{43}\?return=[^\s""<]+")]
    private static partial Regex LinkWithReturn();
}
