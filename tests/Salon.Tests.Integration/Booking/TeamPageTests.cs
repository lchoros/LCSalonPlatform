using System.Net;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Salon.Core.Staff;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Booking;

/// <summary>
/// The salon's team page (ADR 0109): on the salon's address only, the active people who take bookings in the salon's
/// order, each with the face, the name, the role line, the bio and "Book with …" to the service list with only their
/// services. Nothing private is ever on it; another salon's people never show; "Staff" is on the public menu.
/// </summary>
[Collection(SharedDatabase.Name)]
public partial class TeamPageTests(SalonWebApplicationFactory factory) : IAsyncLifetime
{
    private const string HostA = "studio-20.localhost";
    private const string HostB = "salon-pl.localhost";

    private Tenant _studio = null!;
    private Tenant _polish = null!;
    private StaffMember _anna = null!;
    private StaffMember _tom = null!;
    private StaffMember _kasia = null!;

    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        _studio = await factory.CreateTenantAsync("studio-20", name: "Studio 20");
        _polish = await factory.CreateTenantAsync("salon-pl", "pl-PL", "PLN", "Salon PL");
        await factory.CreateTenantAsync("empty-salon", name: "Empty Salon");
        var now = SystemClock.Instance.GetCurrentInstant();
        _anna = new StaffMember
        {
            DisplayName = "Anna Kowalska",
            SortOrder = 2,
            CreatedAt = now,
            Title = "Colourist",
            Bio = "Ten years of colour.\nLoves a bold balayage.",
            Email = "anna.private@studio20.example",
            Phone = "07700 900123",
            ServiceCommissionPercent = 12.5m,
            CalendarFeedToken = "secret-feed-token-anna",
        };
        _tom = new StaffMember { DisplayName = "Tom Reed", SortOrder = 1, CreatedAt = now };
        var zoe = new StaffMember { DisplayName = "Zoe Left", SortOrder = 3, CreatedAt = now, IsActive = false, Title = "Stylist" };
        var owner = new StaffMember { DisplayName = "Olivia Owner", SortOrder = 0, CreatedAt = now, IsBookable = false };
        await AddAsync(_studio.Id, _anna, _tom, zoe, owner);
        _kasia = new StaffMember { DisplayName = "Kasia Nowak", SortOrder = 1, CreatedAt = now, Title = "Fryzjerka" };
        await AddAsync(_polish.Id, _kasia);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task The_page_is_on_the_salon_s_address_only()
    {
        using var platform = factory.ClientFor("localhost");

        (await platform.GetAsync(new Uri("/team", UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Active_people_who_take_bookings_are_shown_in_the_salon_s_order()
    {
        using var client = factory.ClientFor(HostA);

        var html = await GetAsync(client, "/team");

        html.ShouldContain("data-testid=\"team-title\">Our team<");
        Names(html).ShouldBe(["Tom Reed", "Anna Kowalska"]);
        html.ShouldNotContain("Zoe Left", Case.Sensitive, "she has left");
        html.ShouldNotContain("Olivia Owner", Case.Sensitive, "she takes no bookings");
        html.ShouldContain("data-testid=\"team-role\">Colourist<");
        html.ShouldContain("data-testid=\"team-bio\">Ten years of colour.\nLoves a bold balayage.<");
        Regex.Count(html, "data-testid=\"team-role\"").ShouldBe(1, "Tom has no role line, so none is shown");
        Regex.Count(html, "data-testid=\"team-bio\"").ShouldBe(1);
    }

    [Fact]
    public async Task Each_person_leads_to_the_service_list_with_only_their_services()
    {
        using var client = factory.ClientFor(HostA);

        var html = await GetAsync(client, "/team");

        html.ShouldContain($"<a href=\"/book?staff={_anna.Id}\" class=\"btn btn-primary mt-auto w-full\" data-testid=\"team-book\">Book with Anna</a>");
        html.ShouldContain($"<a href=\"/book?staff={_tom.Id}\" class=\"btn btn-primary mt-auto w-full\" data-testid=\"team-book\">Book with Tom</a>");
    }

    [Fact]
    public async Task Nothing_private_is_ever_on_the_page()
    {
        using var client = factory.ClientFor(HostA);

        var html = await GetAsync(client, "/team");

        html.ShouldNotContain("anna.private@studio20.example");
        html.ShouldNotContain("07700 900123");
        html.ShouldNotContain("12.5");
        html.ShouldNotContain("secret-feed-token-anna");
        html.ShouldNotContain("mailto:");
        html.ShouldNotContain("tel:");
    }

    [Fact]
    public async Task Each_salon_shows_only_its_own_people_and_the_polish_salon_speaks_polish()
    {
        using var polish = factory.ClientFor(HostB);
        using var studio = factory.ClientFor(HostA);

        var pl = await GetAsync(polish, "/team");
        var en = await GetAsync(studio, "/team");

        Names(pl).ShouldBe(["Kasia Nowak"]);
        pl.ShouldContain("data-testid=\"team-title\">Nasz zespół<");
        pl.ShouldContain("data-testid=\"team-role\">Fryzjerka<");
        pl.ShouldContain($"href=\"/book?staff={_kasia.Id}\"");
        pl.ShouldContain(">Umów wizytę: Kasia</a>");
        pl.ShouldContain(">Zespół</a>");
        en.ShouldNotContain("Kasia");
    }

    [Fact]
    public async Task A_salon_with_nobody_to_book_says_so()
    {
        using var client = factory.ClientFor("empty-salon.localhost");

        var html = await GetAsync(client, "/team");

        html.ShouldContain("data-testid=\"team-empty\"");
        html.ShouldNotContain("data-testid=\"team-member\"");
    }

    [Fact]
    public async Task Staff_is_on_the_public_menu_and_marked_on_its_page()
    {
        using var client = factory.ClientFor(HostA);

        var team = await GetAsync(client, "/team");
        var about = await GetAsync(client, "/about");

        team.ShouldContain("<a href=\"/team\" class=\"public-menu-link\" data-testid=\"public-menu-team\" aria-current=\"page\">Staff</a>");
        about.ShouldContain("<a href=\"/team\" class=\"public-menu-link\" data-testid=\"public-menu-team\">Staff</a>");
        MenuKeys(team).ShouldBe(["services", "about", "team"]);
    }

    private async Task AddAsync(Guid tenantId, params StaffMember[] people)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
        db.StaffMembers.AddRange(people);
        await db.SaveChangesAsync();
    }

    private static async Task<string> GetAsync(HttpClient client, string path)
    {
        var response = await client.GetAsync(new Uri(path, UriKind.Relative));
        response.StatusCode.ShouldBe(HttpStatusCode.OK, path);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    private static List<string> Names(string html) => [.. NamePattern().Matches(html).Select(m => m.Groups["name"].Value)];

    private static List<string> MenuKeys(string html) => [.. MenuPattern().Matches(html).Select(m => m.Groups["key"].Value)];

    [GeneratedRegex("data-testid=\"team-name\">(?<name>[^<]+)</h2>")]
    private static partial Regex NamePattern();

    [GeneratedRegex("data-testid=\"public-menu-(?<key>[a-z]+)\"")]
    private static partial Regex MenuPattern();
}