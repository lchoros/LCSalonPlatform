using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Salon.Core.Identity;
using Salon.Core.Settings;
using Salon.Core.Tenancy;
using Salon.Services.Settings;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Settings;

/// <summary>
/// The "Start times" settings page (ADR 0111): the owner ticks whether clients booking online are offered start times
/// that suit the diary. Off by default, owner only, anti-forgery checked, saved per salon, in the salon's language.
/// </summary>
[Collection(SharedDatabase.Name)]
public class StartTimesSettingsPageTests(SalonWebApplicationFactory factory) : IAsyncLifetime
{
    private const string Path = "/admin/settings/start-times";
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

        html.ShouldContain("data-testid=\"start-times-form\"");
        html.ShouldContain("Start times offered online");
        html.ShouldContain("Offer start times that suit the diary");
        html.ShouldContain("Clients are offered the time straight after another appointment, and no time that would leave a gap shorter than your shortest service.");
        Tick(html).ShouldNotContain("checked");
        html.ShouldContain("href=\"/admin/settings/start-times\" data-testid=\"settings-nav-start-times\" aria-current=\"page\"");
        (await GetAsync(client, "/admin/settings/waitlist")).ShouldContain("href=\"/admin/settings/start-times\" data-testid=\"settings-nav-start-times\"");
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
        after.ShouldContain("The start times setting has been saved.");
        Tick(after).ShouldContain("checked");
        (await LoadAsync(_studio.Id)).TidyStartTimes.ShouldBeTrue();
        (await LoadAsync(_studio.Id)).SlotStepMinutes.ShouldBe(10, "the booking rules this page does not show keep their values");
        (await LoadAsync(_polish.Id)).TidyStartTimes.ShouldBeFalse("the other salon keeps its own setting");

        var off = await PostAsync(client, tick: false);

        off.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await LoadAsync(_studio.Id)).TidyStartTimes.ShouldBeFalse();
        Tick(await GetAsync(client, Path)).ShouldNotContain("checked");
    }

    /// <summary>ADR 0171: how many days ahead clients book online, sixty to begin with.</summary>
    [Fact]
    public async Task The_owner_changes_how_far_ahead_clients_book_online()
    {
        using var client = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        await SaveAsync(_studio.Id, s => s.SlotStepMinutes = 10);

        var html = await GetAsync(client, Path);
        html.ShouldContain("How many days ahead clients can book online");
        html.ShouldContain("The desk can always book up to a year ahead.");
        Days(html).ShouldContain("value=\"60\"");
        Days(html).ShouldContain("min=\"1\" max=\"365\"");

        foreach (var days in new[] { "1", "365", "90" })
        {
            (await PostAsync(client, tick: false, days)).StatusCode.ShouldBe(HttpStatusCode.Redirect);
            Days(await GetAsync(client, Path)).ShouldContain($"value=\"{days}\"");
        }

        var saved = await LoadAsync(_studio.Id);
        (saved.MaxAdvanceDays, saved.SlotStepMinutes).ShouldBe((90, 10));
        (await LoadAsync(_polish.Id)).MaxAdvanceDays.ShouldBe(60, "the other salon keeps its own setting");
    }

    [Theory]
    [InlineData("0", "Days must be between 1 and 365.")]
    [InlineData("366", "Days must be between 1 and 365.")]
    [InlineData("", "Enter a number of days.")]
    [InlineData("soon", null)]
    public async Task A_number_of_days_that_makes_no_sense_is_refused_beside_its_field(string days, string? message)
    {
        using var client = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);

        var response = await PostAsync(client, tick: true, days);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
        var error = System.Text.RegularExpressions.Regex.Match(html, "data-testid=\"MaxAdvanceDays-error\">(?<text>[^<]*)<").Groups["text"].Value;
        error.ShouldNotBeEmpty();
        if (message is not null)
        {
            error.ShouldBe(message);
        }

        Tick(html).ShouldContain("checked", Case.Sensitive, "what was chosen is kept");
        var saved = await LoadAsync(_studio.Id);
        (saved.MaxAdvanceDays, saved.TidyStartTimes).ShouldBe((60, false));
    }

    [Theory]
    [InlineData("-5", "1")]
    [InlineData("5000", "365")]
    public async Task A_stored_number_out_of_bounds_is_shown_as_the_one_that_applies_and_can_be_saved(string stored, string shown)
    {
        await using (var scope = factory.CreateTenantScope(_studio.Id))
        {
            await scope.ServiceProvider.GetRequiredService<ISettingService>().SetRawAsync("BookingSettings.MaxAdvanceDays", stored);
        }

        using var client = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);

        Days(await GetAsync(client, Path)).ShouldContain($"value=\"{shown}\"");
        (await PostAsync(client, tick: true, shown)).StatusCode.ShouldBe(HttpStatusCode.Redirect);
    }

    [Fact]
    public async Task The_page_speaks_the_salon_language()
    {
        using var client = await factory.SignedInClientAsync(HostB, _polish.Id, Role.Owner);

        var html = await GetAsync(client, Path);

        html.ShouldContain("Godziny rozpoczęcia w rezerwacji online");
        html.ShouldContain("Proponuj godziny dopasowane do grafiku");
        html.ShouldContain("Na ile dni naprzód klienci mogą rezerwować online");
        (await PostAsync(client, tick: true)).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await GetAsync(client, Path)).ShouldContain("Ustawienie godzin rozpoczęcia zostało zapisane.");
        (await LoadAsync(_polish.Id)).TidyStartTimes.ShouldBeTrue();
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
        (await LoadAsync(_studio.Id)).TidyStartTimes.ShouldBeFalse();
    }

    [Fact]
    public async Task A_post_without_the_anti_forgery_token_is_refused()
    {
        using var client = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);

        var response = await client.PostAsync(new Uri(Path, UriKind.Relative), Form(true, null));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await LoadAsync(_studio.Id)).TidyStartTimes.ShouldBeFalse();
    }

    private static async Task<string> GetAsync(HttpClient client, string path)
    {
        var response = await client.GetAsync(new Uri(path, UriKind.Relative));
        response.StatusCode.ShouldBe(HttpStatusCode.OK, path);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, bool tick, string days = "60")
    {
        var token = IdentityTestClient.AntiForgeryToken(await GetAsync(client, Path));
        return await client.PostAsync(new Uri(Path, UriKind.Relative), Form(tick, token, days));
    }

    /// <summary>An unticked box is not posted at all, as a browser does.</summary>
    private static FormUrlEncodedContent Form(bool tick, string? token, string days = "60")
    {
        var fields = new Dictionary<string, string> { ["MaxAdvanceDays"] = days };
        if (tick)
        {
            fields["TidyStartTimes"] = "true";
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
        var start = html.IndexOf("<input id=\"TidyStartTimes\"", StringComparison.Ordinal);
        start.ShouldBeGreaterThanOrEqualTo(0, "no tick box");
        return html[start..(html.IndexOf('>', start) + 1)];
    }

    /// <summary>The whole number box tag.</summary>
    private static string Days(string html)
    {
        var start = html.IndexOf("<input id=\"MaxAdvanceDays\"", StringComparison.Ordinal);
        start.ShouldBeGreaterThanOrEqualTo(0, "no number box");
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