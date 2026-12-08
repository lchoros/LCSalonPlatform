using System.Net;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using Salon.Core.Identity;
using Salon.Core.Settings;
using Salon.Core.Tenancy;
using Salon.Services.Settings;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Settings;

/// <summary>
/// The "Button colour" settings page (ADR 0105): the owner picks the colour of the salon's buttons and chosen states
/// from a few calm colours. The choice is the salon's: its booking pages and its back office wear it, other salons
/// keep their own. Owner only; today's purple until something else is chosen.
/// </summary>
[Collection(SharedDatabase.Name)]
public partial class ButtonColourSettingsPageTests(SalonWebApplicationFactory factory) : IAsyncLifetime
{
    private const string Path = "/admin/settings/look";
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
    public async Task The_owner_sees_six_colours_with_purple_chosen_and_the_page_is_in_the_settings_menu()
    {
        using var client = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);

        var html = await GetAsync(client, Path);

        html.ShouldContain("data-testid=\"button-colour-form\"");
        Choices(html).ShouldBe(["purple", "lavender", "sage", "blue", "rose", "charcoal"]);
        Names(html).ShouldBe(["Purple", "Calm purple", "Calm green", "Calm blue", "Dusty rose", "Charcoal"]);
        Chosen(html).ShouldBe("purple");
        // Each choice shows a sample button in its own colour.
        html.ShouldContain("<span data-accent=\"sage\" class=\"btn btn-compact btn-primary pointer-events-none\" aria-hidden=\"true\">Book</span>");
        html.ShouldContain("href=\"/admin/settings/look\" data-testid=\"settings-nav-look\" aria-current=\"page\"");
        (await GetAsync(client, "/admin/settings/notifications")).ShouldContain("href=\"/admin/settings/look\" data-testid=\"settings-nav-look\"");
        // Purple is how every page looked before; its shades are the theme's own.
        html.ShouldContain("<html lang=\"en-GB\" class=\"h-full bg-stone-50\" data-accent=\"purple\">");
    }

    [Fact]
    public async Task Saving_a_colour_dresses_this_salons_pages_only_and_confirms()
    {
        using var client = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);

        var response = await PostAsync(client, "sage");

        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        response.Headers.Location!.OriginalString.ShouldBe(Path);
        var after = await GetAsync(client, Path);
        after.ShouldContain("The button colour has been saved.");
        Chosen(after).ShouldBe("sage");
        (await LoadAsync(_studio.Id)).ButtonColour.ShouldBe("sage");
        (await LoadAsync(_polish.Id)).ButtonColour.ShouldBe("purple", "the other salon keeps its own");

        // The back office and the client's booking pages both wear it; the other salon's do not.
        after.ShouldContain("<html lang=\"en-GB\" class=\"h-full bg-stone-50\" data-accent=\"sage\">");
        using var visitor = factory.ClientFor(HostA);
        (await GetAsync(visitor, "/book")).ShouldContain("<html lang=\"en-GB\" class=\"h-full bg-stone-50\" data-accent=\"sage\">");
        using var otherVisitor = factory.ClientFor(HostB);
        (await GetAsync(otherVisitor, "/book")).ShouldNotContain("data-accent=\"sage\"");
    }

    [Fact]
    public async Task A_colour_the_page_does_not_offer_is_refused_and_nothing_is_saved()
    {
        using var client = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);

        var response = await PostAsync(client, "neon");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
        html.ShouldContain("Choose one of the colours.");
        (await LoadAsync(_studio.Id)).ButtonColour.ShouldBe("purple");
    }

    [Fact]
    public async Task The_page_speaks_the_salon_language()
    {
        using var client = await factory.SignedInClientAsync(HostB, _polish.Id, Role.Owner);

        var html = await GetAsync(client, Path);

        html.ShouldContain("Kolor przycisków");
        Names(html).ShouldContain("Spokojna zieleń");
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
        var post = await client.PostAsync(new Uri(Path, UriKind.Relative), Form("rose", token));

        get.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        get.Headers.Location.ShouldNotBeNull().AbsolutePath.ShouldBe("/account/denied");
        post.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        post.Headers.Location.ShouldNotBeNull().AbsolutePath.ShouldBe("/account/denied");
        (await LoadAsync(_studio.Id)).ButtonColour.ShouldBe("purple");
    }

    [Fact]
    public async Task A_post_without_the_anti_forgery_token_is_refused()
    {
        using var client = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);

        var response = await client.PostAsync(new Uri(Path, UriKind.Relative), Form("rose", null));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await LoadAsync(_studio.Id)).ButtonColour.ShouldBe("purple");
    }

    private static async Task<string> GetAsync(HttpClient client, string path)
    {
        var response = await client.GetAsync(new Uri(path, UriKind.Relative));
        response.StatusCode.ShouldBe(HttpStatusCode.OK, path);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string colour)
    {
        var token = IdentityTestClient.AntiForgeryToken(await GetAsync(client, Path));
        return await client.PostAsync(new Uri(Path, UriKind.Relative), Form(colour, token));
    }

    private static FormUrlEncodedContent Form(string colour, string? token)
    {
        var fields = new Dictionary<string, string> { ["Colour"] = colour };
        if (token is not null)
        {
            fields["__RequestVerificationToken"] = token;
        }

        return new FormUrlEncodedContent(fields);
    }

    private static List<string> Choices(string html) => [.. ChoicePattern().Matches(html).Select(m => m.Groups[1].Value)];

    private static List<string> Names(string html) => [.. NamePattern().Matches(html).Select(m => m.Groups[1].Value)];

    private static string Chosen(string html) => ChosenPattern().Match(html).Groups[1].Value;

    private async Task<LookSettings> LoadAsync(Guid tenantId)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        return await scope.ServiceProvider.GetRequiredService<ISettingService>().LoadAsync<LookSettings>();
    }

    [GeneratedRegex("name=\"Colour\" type=\"radio\" value=\"([a-z]+)\"")]
    private static partial Regex ChoicePattern();

    [GeneratedRegex("data-testid=\"button-colour-name\">([^<]+)</span>")]
    private static partial Regex NamePattern();

    [GeneratedRegex("name=\"Colour\" type=\"radio\" value=\"([a-z]+)\" checked=\"checked\"")]
    private static partial Regex ChosenPattern();
}