using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Salon.Core.Identity;
using Salon.Core.Settings;
using Salon.Core.Tenancy;
using Salon.Services.Settings;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Settings;

/// <summary>
/// The "Booking gaps" settings page (ADR 0135): the owner ticks whether clients booking online may be offered a time
/// inside another visit's processing gap. Off by default, owner only, anti-forgery checked, saved per salon, in the
/// salon's language.
/// </summary>
[Collection(SharedDatabase.Name)]
public class BookingGapsSettingsPageTests(SalonWebApplicationFactory factory) : IAsyncLifetime
{
    private const string Path = "/admin/settings/booking-gaps";
    private const string HostA = "studio-20.localhost";
    private const string HostB = "salon-pl.localhost";

    private Tenant _studio = null!;
    private Tenant _polish = null!;

    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        _studio = await factory.CreateTenantAsync("studio-20", name: "Studio 20");
        _polish = await factory.CreateTenantAsync("salon-pl", "pl-PL", "PLN", "Salon PL");
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task The_owner_sees_the_tick_off_with_its_explanation_and_the_page_is_in_the_settings_menu()
    {
        using var client = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);

        var html = await GetAsync(client, Path);

        html.ShouldContain("data-testid=\"booking-gaps-form\"");
        html.ShouldContain("Booking into a service's gap");
        html.ShouldContain("Offer clients a time inside another visit's gap");
        Tick(html).ShouldNotContain("checked");
        html.ShouldContain("href=\"/admin/settings/booking-gaps\" data-testid=\"settings-nav-booking-gaps\" aria-current=\"page\"");
        (await GetAsync(client, "/admin/settings/start-times")).ShouldContain("href=\"/admin/settings/booking-gaps\" data-testid=\"settings-nav-booking-gaps\"");
    }

    [Fact]
    public async Task Ticking_saves_it_for_this_salon_only_and_unticking_switches_it_off()
    {
        using var client = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        await SaveAsync(_studio.Id, s => s.SlotStepMinutes = 10);

        var on = await PostAsync(client, tick: true);

        on.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        on.Headers.Location!.OriginalString.ShouldBe(Path);
        var after = await GetAsync(client, Path);
        after.ShouldContain("The booking gap setting has been saved.");
        Tick(after).ShouldContain("checked");
        (await LoadAsync(_studio.Id)).OnlineBookingInGaps.ShouldBeTrue();
        (await LoadAsync(_studio.Id)).SlotStepMinutes.ShouldBe(10, "the booking rules this page does not show keep their values");
        (await LoadAsync(_polish.Id)).OnlineBookingInGaps.ShouldBeFalse("the other salon keeps its own setting");

        var off = await PostAsync(client, tick: false);

        off.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await LoadAsync(_studio.Id)).OnlineBookingInGaps.ShouldBeFalse();
        Tick(await GetAsync(client, Path)).ShouldNotContain("checked");
    }

    [Fact]
    public async Task The_page_speaks_the_salon_language()
    {
        using var client = await factory.SignedInClientAsync(HostB, _polish.Id, Role.Owner);

        var html = await GetAsync(client, Path);

        html.ShouldContain("Rezerwacje w przerwie usługi");
        html.ShouldContain("Proponuj klientom termin w przerwie innej wizyty");
        (await PostAsync(client, tick: true)).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await GetAsync(client, Path)).ShouldContain("Ustawienie rezerwacji w przerwie zostało zapisane.");
        (await LoadAsync(_polish.Id)).OnlineBookingInGaps.ShouldBeTrue();
    }

    [Theory]
    [InlineData(Role.Manager)]
    [InlineData(Role.Receptionist)]
    public async Task Only_the_owner_may_open_or_post_the_page(Role role)
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner, "owner@studio-20.test");
        var token = IdentityTestClient.AntiForgeryToken(await GetAsync(owner, Path));
        using var client = await factory.SignedInClientAsync(HostA, _studio.Id, role, $"{role}@studio-20.test");

        var get = await client.GetAsync(new Uri(Path, UriKind.Relative));
        var post = await client.PostAsync(new Uri(Path, UriKind.Relative), Form(true, token));

        get.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        get.Headers.Location.ShouldNotBeNull().AbsolutePath.ShouldBe("/account/denied");
        post.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        post.Headers.Location.ShouldNotBeNull().AbsolutePath.ShouldBe("/account/denied");
        (await LoadAsync(_studio.Id)).OnlineBookingInGaps.ShouldBeFalse();
    }

    [Fact]
    public async Task A_post_without_the_anti_forgery_token_is_refused()
    {
        using var client = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);

        var response = await client.PostAsync(new Uri(Path, UriKind.Relative), Form(true, null));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await LoadAsync(_studio.Id)).OnlineBookingInGaps.ShouldBeFalse();
    }

    private static async Task<string> GetAsync(HttpClient client, string path)
    {
        var response = await client.GetAsync(new Uri(path, UriKind.Relative));
        response.StatusCode.ShouldBe(HttpStatusCode.OK, path);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, bool tick)
    {
        var token = IdentityTestClient.AntiForgeryToken(await GetAsync(client, Path));
        return await client.PostAsync(new Uri(Path, UriKind.Relative), Form(tick, token));
    }

    /// <summary>An unticked box is not posted at all, as a browser does.</summary>
    private static FormUrlEncodedContent Form(bool tick, string? token)
    {
        var fields = new Dictionary<string, string>();
        if (tick)
        {
            fields["OnlineBookingInGaps"] = "true";
        }

        if (token is not null)
        {
            fields["__RequestVerificationToken"] = token;
        }

        return new FormUrlEncodedContent(fields);
    }

    /// <summary>The whole tick box tag, so a test can look at its attributes.</summary>
    private static string Tick(string html)
    {
        var start = html.IndexOf("<input id=\"OnlineBookingInGaps\"", StringComparison.Ordinal);
        start.ShouldBeGreaterThanOrEqualTo(0, "no tick box");
        return html[start..(html.IndexOf('>', start) + 1)];
    }

    private async Task<BookingSettings> LoadAsync(Guid tenantId)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        return await scope.ServiceProvider.GetRequiredService<ISettingService>().LoadAsync<BookingSettings>();
    }

    private async Task SaveAsync(Guid tenantId, Action<BookingSettings> change)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        var settings = scope.ServiceProvider.GetRequiredService<ISettingService>();
        var current = await settings.LoadAsync<BookingSettings>();
        change(current);
        await settings.SaveAsync(current);
    }
}