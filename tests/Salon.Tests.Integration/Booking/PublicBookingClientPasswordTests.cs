using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NodaTime.Text;
using Salon.Services.ClientPortal;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Booking;

/// <summary>
/// A booking offers the password to a client who has one (ADR 0159), brings them back to the step they left, and still
/// takes a guest with nothing but the code.
/// </summary>
public partial class PublicBookingTests
{
    private const string ClientPassword = "Correct-horse-9";

    [Fact]
    public async Task With_passwords_on_get_started_offers_one_and_the_client_comes_back_to_the_step_and_books()
    {
        await using var host = PasswordsOn(getStarted: true);
        var olivia = await CardAsync("Olivia", "Brown", Phone, OliviaEmail);
        await PasswordAsync(host, OliviaEmail);
        using var client = ClientOf(host, HostA);
        var details = DetailsPath(At(10, 0), _annaId);
        var signIn = "/my-bookings/password?return=" + Uri.EscapeDataString(details);

        var start = await GetAsync(client, $"/book/{_serviceId}/start?return={Uri.EscapeDataString(details)}");
        start.ShouldContain("data-testid=\"get-started-form\"");
        start.ShouldContain($"href=\"{signIn}\"");
        var form = await GetAsync(client, signIn);
        form.ShouldContain($"href=\"{details}\" class=\"font-medium underline underline-offset-4\" data-testid=\"portal-back-to-booking\"");
        var signedIn = await PostAsync(client, "/my-bookings/password", new() { ["Email"] = OliviaEmail, ["Password"] = ClientPassword, ["return"] = details }, form);

        signedIn.Headers.Location!.OriginalString.ShouldBe(details);
        var step = await GetAsync(client, details);
        step.ShouldContain("data-testid=\"signed-in-name\">Olivia Brown<");
        var booked = await PostAsync(client, $"/book/{_serviceId}/confirm", new()
        {
            ["Start"] = InstantPattern.ExtendedIso.Format(At(10, 0)),
            ["StaffMemberId"] = _annaId.ToString(),
        }, step);
        booked.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await AppointmentsAsync(_studio.Id)).ShouldHaveSingleItem().ClientId.ShouldBe(olivia);
    }

    [Fact]
    public async Task With_passwords_on_a_guest_still_books_with_nothing_but_the_code()
    {
        await using var host = PasswordsOn(getStarted: true);
        using var client = ClientOf(host, HostA);

        (await ProveAsync(host, client, OliviaEmail)).Headers.Location!.OriginalString.ShouldBe(DetailsPath(At(10, 0), _annaId));
        var form = await GetAsync(client, DetailsPath(At(10, 0), _annaId));
        var booked = await PostAsync(client, $"/book/{_serviceId}/details", Fields(At(10, 0), _annaId), form);

        booked.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await AppointmentsAsync(_studio.Id)).Count.ShouldBe(1);
    }

    [Fact]
    public async Task With_passwords_on_and_get_started_off_the_form_offers_the_password_page()
    {
        await using var host = PasswordsOn(getStarted: false);
        using var client = ClientOf(host, HostA);
        var details = DetailsPath(At(10, 0), _annaId);

        var page = await GetAsync(client, details);

        page.ShouldContain($"href=\"/my-bookings/password?return={Uri.EscapeDataString(details)}\"");
        page.ShouldContain("Sign in with your email address and password and skip this form.");
        page.ShouldContain("name=\"FirstName\"");
    }

    private WebApplicationFactory<Program> PasswordsOn(bool getStarted)
        => factory.WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Features:TextCodes"] = "false",
            ["Features:GetStarted"] = getStarted ? "true" : "false",
            ["Features:ClientPasswords"] = "true",
        })));

    private async Task PasswordAsync(WebApplicationFactory<Program> host, string email)
    {
        await using var scope = host.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<Salon.Core.Tenancy.IMutableTenantContext>().SetTenant(_studio.Id);
        var service = scope.ServiceProvider.GetRequiredService<IClientPasswordService>();
        var id = await service.RequestCodeAsync(email);
        await service.VerifyAsync(id, Salon.Core.Booking.CodeChannel.Email, CodeIn(EmailsOf(host).Messages[^1].TextBody!));
        (await service.SetAsync(new ClientAccountProof(id), new ClientPasswordChoice(ClientPassword))).Outcome.ShouldBe(ClientPasswordOutcome.Saved);
    }
}
