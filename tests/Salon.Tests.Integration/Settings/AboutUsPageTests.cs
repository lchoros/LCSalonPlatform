using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Salon.Core.Identity;
using Salon.Core.Settings;
using Salon.Core.Tenancy;
using Salon.Services.Settings;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Settings;

/// <summary>
/// Where the owner writes the "About us" page (ADR 0108): a settings tab, owner only, with a short plain-text intro, the
/// facilities as ticks from a fixed list and one https link. Stored per salon as typed settings; what cannot be saved is
/// named next to its field and nothing is stored.
/// </summary>
[Collection(SharedDatabase.Name)]
public class AboutUsPageTests(SalonWebApplicationFactory factory) : IAsyncLifetime
{
    private const string Path = "/admin/settings/about-us";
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
    public async Task The_owner_finds_an_empty_form_under_its_own_tab()
    {
        using var client = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);

        var html = await GetAsync(client, Path);

        html.ShouldContain("data-testid=\"about-us-form\"");
        html.ShouldContain("href=\"/admin/settings/about-us\" data-testid=\"settings-nav-about-us\" aria-current=\"page\"");
        html.ShouldContain("maxlength=\"600\"");
        html.ShouldContain("<textarea id=\"Intro\" name=\"Intro\"");
        foreach (var amenity in new[] { "Parking", "CardPayments", "ChildFriendly", "WiFi", "StepFreeAccess" })
        {
            Checkbox(html, amenity).ShouldNotContain("checked");
        }

        html.ShouldContain("Card payments accepted");
        html.ShouldContain("Step-free access");
        html.ShouldContain("href=\"/about\"", Case.Sensitive, "the page links to what clients see");
        (await GetAsync(client, "/admin/settings/salon-details")).ShouldContain("data-testid=\"settings-nav-about-us\"");
    }

    [Fact]
    public async Task The_owner_saves_and_sees_it_again_and_the_other_salon_keeps_nothing()
    {
        using var client = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);

        var response = await PostAsync(client, Fields("  A small salon near the station.\r\nWalk-ins welcome.  ", ["Parking", "WiFi"], " https://www.facebook.com/studio20 "));

        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        response.Headers.Location!.OriginalString.ShouldBe(Path);
        var after = await GetAsync(client, Path);
        after.ShouldContain("data-testid=\"flash\"");
        after.ShouldContain("The “About us” page has been saved.");
        after.ShouldContain(">A small salon near the station.\nWalk-ins welcome.</textarea>");
        Checkbox(after, "Parking").ShouldContain("checked");
        Checkbox(after, "WiFi").ShouldContain("checked");
        Checkbox(after, "ChildFriendly").ShouldNotContain("checked");
        after.ShouldContain("value=\"https://www.facebook.com/studio20\"");

        var saved = await LoadAsync(_studio.Id);
        saved.Intro.ShouldBe("A small salon near the station.\nWalk-ins welcome.");
        saved.Amenities.ShouldBe(Amenities.Parking | Amenities.WiFi);
        saved.SocialLink.ShouldBe("https://www.facebook.com/studio20");
        var other = await LoadAsync(_polish.Id);
        other.Intro.ShouldBeNull();
        other.Amenities.ShouldBe(Amenities.None);
        other.SocialLink.ShouldBeNull();
    }

    [Fact]
    public async Task Emptying_the_form_takes_everything_off_the_page()
    {
        await SaveAsync(_studio.Id, new AboutSettings { Intro = "Hello", Amenities = Amenities.Parking, SocialLink = "https://www.facebook.com/studio20" });
        using var client = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);

        (await PostAsync(client, Fields("   ", [], ""))).StatusCode.ShouldBe(HttpStatusCode.Redirect);

        var saved = await LoadAsync(_studio.Id);
        saved.Intro.ShouldBeNull();
        saved.Amenities.ShouldBe(Amenities.None);
        saved.SocialLink.ShouldBeNull();
    }

    [Theory]
    [InlineData("Intro", "TOO_LONG", "Use at most 600 characters.")]
    [InlineData("Intro", "<b>Welcome</b>", "Write plain text: tags such as <b> are not shown on the page.")]
    [InlineData("SocialLink", "http://www.facebook.com/studio20", "Enter the whole address of the page, starting with https://, for example https://www.facebook.com/yoursalon.")]
    [InlineData("SocialLink", "facebook.com/studio20", "Enter the whole address of the page, starting with https://, for example https://www.facebook.com/yoursalon.")]
    [InlineData("SocialLink", "javascript:alert(1)", "Enter the whole address of the page, starting with https://, for example https://www.facebook.com/yoursalon.")]
    public async Task What_cannot_be_saved_is_named_next_to_its_field_and_nothing_is_stored(string field, string value, string message)
    {
        using var client = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        var fields = Fields("Hello", ["Parking"], "https://www.facebook.com/studio20");
        fields.RemoveAll(pair => pair.Key == field);
        fields.Add(new(field, value == "TOO_LONG" ? new string('a', 599) + "\r\nb" : value));

        var response = await PostAsync(client, fields);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
        html.ShouldContain($"data-testid=\"{field}-error\">{message}<");
        html.ShouldContain($"id=\"{field}\"");
        Checkbox(html, "Parking").ShouldContain("checked", Case.Sensitive, "what was ticked is kept");
        (await LoadAsync(_studio.Id)).Intro.ShouldBeNull();
    }

    [Fact]
    public async Task Six_hundred_characters_with_a_line_break_fit()
    {
        using var client = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);

        var response = await PostAsync(client, Fields(new string('a', 598) + "\r\nb", [], ""));

        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await LoadAsync(_studio.Id)).Intro!.Length.ShouldBe(600);
    }

    [Fact]
    public async Task A_facility_that_is_not_on_the_list_is_refused()
    {
        using var client = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);

        var response = await PostAsync(client, Fields("Hello", ["Parking", "Jacuzzi"], ""));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync()).ShouldContain("data-testid=\"Amenities-error\">Tick facilities from the list.<");
        (await LoadAsync(_studio.Id)).Amenities.ShouldBe(Amenities.None);

        var combined = await PostAsync(client, Fields("Hello", ["3"], ""));
        combined.StatusCode.ShouldBe(HttpStatusCode.OK, "a number standing for two facilities at once is not one of the list");
        (await LoadAsync(_studio.Id)).Amenities.ShouldBe(Amenities.None);
    }

    [Fact]
    public async Task Only_the_owner_changes_it_and_never_without_a_token()
    {
        using var manager = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Manager);
        (await manager.GetAsync(new Uri(Path, UriKind.Relative))).Headers.Location.ShouldNotBeNull().AbsolutePath.ShouldBe("/account/denied");
        (await GetAsync(manager, "/admin/settings/messages")).ShouldNotContain("settings-nav-about-us");

        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        var withoutToken = await owner.PostAsync(new Uri(Path, UriKind.Relative), new FormUrlEncodedContent(Fields("Hello", ["Parking"], "")));
        withoutToken.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await LoadAsync(_studio.Id)).Intro.ShouldBeNull();

        using var anonymous = factory.ClientFor(HostA);
        (await anonymous.GetAsync(new Uri(Path, UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.Redirect);
    }

    [Fact]
    public async Task The_page_speaks_the_salon_language()
    {
        using var client = await factory.SignedInClientAsync(HostB, _polish.Id, Role.Owner);

        var html = await GetAsync(client, Path);
        html.ShouldContain("O nas");
        html.ShouldContain("Płatność kartą");

        var refused = WebUtility.HtmlDecode(await (await PostAsync(client, Fields("Hej", [], "http://facebook.com/salon"))).Content.ReadAsStringAsync());
        refused.ShouldContain("Podaj pełny adres strony zaczynający się od https://");
    }

    private static List<KeyValuePair<string, string>> Fields(string intro, string[] amenities, string socialLink)
        => [new("Intro", intro), .. amenities.Select(a => new KeyValuePair<string, string>("Amenities", a)), new("SocialLink", socialLink)];

    /// <summary>The whole <c>&lt;input&gt;</c> tag of one facility's tick.</summary>
    private static string Checkbox(string html, string amenity)
    {
        var start = html.IndexOf($"<input id=\"amenity-{amenity}\"", StringComparison.Ordinal);
        start.ShouldBeGreaterThanOrEqualTo(0, amenity);
        return html[start..(html.IndexOf("/>", start, StringComparison.Ordinal) + 2)];
    }

    private async Task<AboutSettings> LoadAsync(Guid tenantId)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        return await scope.ServiceProvider.GetRequiredService<ISettingService>().LoadAsync<AboutSettings>();
    }

    private async Task SaveAsync(Guid tenantId, AboutSettings settings)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        await scope.ServiceProvider.GetRequiredService<ISettingService>().SaveAsync(settings);
    }

    private static async Task<string> GetAsync(HttpClient client, string path)
    {
        var response = await client.GetAsync(new Uri(path, UriKind.Relative));
        response.StatusCode.ShouldBe(HttpStatusCode.OK, path);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, List<KeyValuePair<string, string>> fields)
    {
        fields.Add(new("__RequestVerificationToken", IdentityTestClient.AntiForgeryToken(await GetAsync(client, Path))));
        return await client.PostAsync(new Uri(Path, UriKind.Relative), new FormUrlEncodedContent(fields));
    }
}