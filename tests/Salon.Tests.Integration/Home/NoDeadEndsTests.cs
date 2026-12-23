using System.Net;
using System.Text.RegularExpressions;
using NodaTime;
using Salon.Core.Appointments;
using Salon.Core.Identity;
using Salon.Core.Tenancy;
using Salon.Tests.Integration.Clients;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Home;

/// <summary>
/// No dead ends for the salon's team (ADR 0084, follow-up 2026-12-09): a login is never shown a way into the back office
/// that its own role is refused. The "Salon admin" button on the pages outside the back office leads to the dashboard,
/// which every role opens; the page a refused login lands on offers the way back to it in words that do not blame the
/// person; the guide offers "Open this page" only where the login may open the page and says who does it elsewhere;
/// and a crawl of every back-office link the Staff and the Receptionist roles are shown proves none of them ends on the
/// refusal.
/// </summary>
[Collection(SharedDatabase.Name)]
public partial class NoDeadEndsTests(SalonWebApplicationFactory factory) : IAsyncLifetime
{
    private const string Host = "studio-20.localhost";
    private const string PolishHost = "salon-pl.localhost";
    private const string DeniedPath = "/account/denied";
    private const string NotYoursEnglish = "Not part of your login: the salon's owner or manager looks after this.";
    private const string NotYoursPolish = "Nie należy do Twojego konta: tym zajmuje się właściciel salonu albo menedżer.";

    /// <summary>The pages the guide is about, in the guide's order.</summary>
    private static readonly string[] GuideTargets = ["/admin/appointments", "/admin/appointments/new", "/admin/services", "/admin/staff", "/book"];

    private Tenant _studio = null!;
    private Tenant _polish = null!;

    public static TheoryData<Role> Roles => [.. Enum.GetValues<Role>()];

    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        _studio = await factory.CreateTenantAsync("studio-20", name: "Studio 20");
        _polish = await factory.CreateTenantAsync("salon-pl", "pl-PL", "PLN", "Salon PL");
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Theory]
    [InlineData(Role.Staff)]
    [InlineData(Role.Receptionist)]
    public async Task The_salon_admin_button_leads_to_the_dashboard_which_the_login_opens(Role role)
    {
        using var client = await factory.SignedInClientAsync(Host, _studio.Id, role);

        foreach (var page in new[] { "/account/password", "/book" })
        {
            var html = await GetOkAsync(client, page);
            html.ShouldContain("<a href=\"/admin\" data-testid=\"back-to-admin\"", customMessage: $"{role} on {page}");
        }

        (await GetOkAsync(client, "/admin")).ShouldContain("data-testid=\"dashboard\"", customMessage: role.ToString());
    }

    [Theory]
    [InlineData(Role.Staff)]
    [InlineData(Role.Receptionist)]
    public async Task A_refused_team_member_gets_the_way_back_to_the_dashboard_in_words_that_do_not_blame_them(Role role)
    {
        using var client = await factory.SignedInClientAsync(Host, _studio.Id, role);

        // Both roles are refused the services (Catalog.Manage); the refusal is where this page is met.
        var refused = await client.GetAsync(new Uri("/admin/services", UriKind.Relative));
        refused.Headers.Location.ShouldNotBeNull().AbsolutePath.ShouldBe(DeniedPath);

        using var denied = await client.GetAsync(new Uri(DeniedPath, UriKind.Relative));
        denied.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        var html = WebUtility.HtmlDecode(await denied.Content.ReadAsStringAsync());
        html.ShouldContain("<a href=\"/admin\" data-testid=\"denied-back\" class=\"btn btn-compact btn-primary\">Back to the dashboard</a>");
        html.ShouldContain("This page is not part of your login. Ask the salon's owner if you need it.");
        html.ShouldNotContain("You do not have access to this page.");
        html.ShouldNotContain("href=\"/book\" data-testid=\"denied-back\"");
    }

    [Fact]
    public async Task Somebody_not_signed_in_keeps_the_way_to_the_services()
    {
        using var stranger = factory.ClientFor(Host);

        using var denied = await stranger.GetAsync(new Uri(DeniedPath, UriKind.Relative));

        denied.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        var html = WebUtility.HtmlDecode(await denied.Content.ReadAsStringAsync());
        html.ShouldContain("<a href=\"/book\" data-testid=\"denied-back\" class=\"btn btn-compact btn-secondary\">Back to services</a>");
        html.ShouldContain("You do not have access to this page. Ask the salon owner if you need it.");
        html.ShouldNotContain("href=\"/admin\"");
    }

    [Fact]
    public async Task The_refusal_speaks_the_salons_language_to_both()
    {
        using var staff = await factory.SignedInClientAsync(PolishHost, _polish.Id, Role.Staff);
        var signedIn = WebUtility.HtmlDecode(await (await staff.GetAsync(new Uri(DeniedPath, UriKind.Relative))).Content.ReadAsStringAsync());
        signedIn.ShouldContain(">Wróć do pulpitu</a>");
        signedIn.ShouldContain("Ta strona nie należy do Twojego konta. Jeśli jej potrzebujesz, poproś właściciela salonu.");
        signedIn.ShouldNotContain(">Identity.", Case.Sensitive);

        using var stranger = factory.ClientFor(PolishHost);
        var signedOut = WebUtility.HtmlDecode(await (await stranger.GetAsync(new Uri(DeniedPath, UriKind.Relative))).Content.ReadAsStringAsync());
        signedOut.ShouldContain(">Wróć do usług</a>");
    }

    [Fact]
    public async Task The_guide_offers_a_staff_login_only_the_booking_page_and_says_who_does_the_rest()
    {
        using var client = await factory.SignedInClientAsync(Host, _studio.Id, Role.Staff);

        var html = await GetOkAsync(client, "/admin/guide");

        OpenLinks(html).ShouldBe(["/book"]);
        NotYoursPattern().Count(html).ShouldBe(4);
        WebUtility.HtmlDecode(html).ShouldContain(NotYoursEnglish);
        SectionCount(html).ShouldBe(GuideTargets.Length, "every step is still explained");
    }

    [Fact]
    public async Task The_guide_offers_a_receptionist_the_diary_and_the_booking_but_not_the_services_or_the_team()
    {
        using var client = await factory.SignedInClientAsync(Host, _studio.Id, Role.Receptionist);

        var html = await GetOkAsync(client, "/admin/guide");

        OpenLinks(html).ShouldBe(["/admin/appointments", "/admin/appointments/new", "/book"]);
        NotYoursPattern().Count(html).ShouldBe(2);
        SectionCount(html).ShouldBe(GuideTargets.Length);
    }

    [Fact]
    public async Task The_guide_offers_the_owner_every_page_and_no_note()
    {
        using var client = await factory.SignedInClientAsync(Host, _studio.Id, Role.Owner);

        var html = await GetOkAsync(client, "/admin/guide");

        OpenLinks(html).ShouldBe(GuideTargets);
        NotYoursPattern().Count(html).ShouldBe(0);
    }

    [Fact]
    public async Task The_guides_note_is_in_the_salons_language()
    {
        using var client = await factory.SignedInClientAsync(PolishHost, _polish.Id, Role.Staff);

        var html = WebUtility.HtmlDecode(await GetOkAsync(client, "/admin/guide"));

        html.ShouldContain(NotYoursPolish);
        html.ShouldNotContain(">Guide.", Case.Sensitive);
    }

    [Theory]
    [MemberData(nameof(Roles))]
    public async Task The_guide_offers_open_exactly_where_the_page_opens_for_the_login(Role role)
    {
        await VisitSeed.SalonAsync(factory, _studio.Id);
        using var client = await factory.SignedInClientAsync(Host, _studio.Id, role);
        var offered = OpenLinks(await GetOkAsync(client, "/admin/guide"));

        foreach (var target in GuideTargets)
        {
            var end = await FollowAsync(client, target);
            offered.Contains(target).ShouldBe(end is null, $"{role}: {target} {(end is null ? "opens" : "ends at " + end)}");
        }
    }

    [Theory]
    [InlineData(Role.Staff)]
    [InlineData(Role.Receptionist)]
    public async Task Every_back_office_link_a_login_is_shown_opens_for_that_login(Role role)
    {
        await SeedTodayAsync();
        using var client = await factory.SignedInClientAsync(Host, _studio.Id, role);

        // The dashboard, the guide and the password page carry the sidebar, the bottom bar and the "Salon admin"
        // button between them; the salon's public front page (the service list, ADR 0139) carries the button too.
        var links = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var page in new[] { "/admin", "/admin/guide", "/account/password", "/book" })
        {
            foreach (var href in HrefPattern().Matches(await GetOkAsync(client, page)).Select(m => WebUtility.HtmlDecode(m.Groups[1].Value)))
            {
                var address = href.Split('#')[0];
                if (address.StartsWith("/admin", StringComparison.Ordinal) || address.StartsWith("/account", StringComparison.Ordinal))
                {
                    links.Add(address);
                }
            }
        }

        links.ShouldContain("/admin");
        links.ShouldContain("/admin/guide");
        links.ShouldContain("/account/password");
        var dead = new List<string>();
        foreach (var link in links)
        {
            if (await FollowAsync(client, link) is { } end)
            {
                dead.Add($"{link} → {end}");
            }
        }

        dead.ShouldBeEmpty($"{role} is shown links it cannot open: {string.Join("; ", dead)} (checked: {string.Join(", ", links)})");
    }

    /// <summary>A day with a visit in the chair, one still to come and one completed and unpaid, so every part of the dashboard has its links.</summary>
    private async Task SeedTodayAsync()
    {
        var (staff, service) = await VisitSeed.SalonAsync(factory, _studio.Id);
        var olivia = await VisitSeed.ClientAsync(factory, _studio.Id, "Olivia", "Brown");
        var now = SystemClock.Instance.GetCurrentInstant();
        await VisitSeed.AppointmentAsync(factory, _studio.Id, olivia, staff, service, now - Duration.FromMinutes(5), AppointmentStatus.Arrived);
        await VisitSeed.AppointmentAsync(factory, _studio.Id, olivia, staff, service, now + Duration.FromMinutes(30), AppointmentStatus.Booked);
        await VisitSeed.AppointmentAsync(factory, _studio.Id, olivia, staff, service, now - Duration.FromMinutes(40), AppointmentStatus.Completed);
    }

    /// <summary>Follows redirects the way a browser does; null when the address ends on a page that opens, else where it ended.</summary>
    private static async Task<string?> FollowAsync(HttpClient client, string address)
    {
        var current = new Uri(address, UriKind.Relative);
        for (var hop = 0; hop < 5; hop++)
        {
            using var response = await client.GetAsync(current);
            if (response.StatusCode == HttpStatusCode.OK)
            {
                return null;
            }

            if (response.Headers.Location is not { } next)
            {
                return $"{(int)response.StatusCode} at {current}";
            }

            var path = next.IsAbsoluteUri ? next.AbsolutePath : next.OriginalString.Split('?')[0];
            if (path is DeniedPath or IdentityTestClient.LoginPath)
            {
                return path;
            }

            current = next;
        }

        return "too many redirects";
    }

    private static async Task<string> GetOkAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(new Uri(path, UriKind.Relative));
        response.StatusCode.ShouldBe(HttpStatusCode.OK, path);
        return await response.Content.ReadAsStringAsync();
    }

    private static string[] OpenLinks(string html) => [.. OpenPattern().Matches(html).Select(m => m.Groups[1].Value)];

    private static int SectionCount(string html) => SectionPattern().Count(html);

    [GeneratedRegex("<a href=\"([^\"]+)\" class=\"[^\"]*\" data-testid=\"guide-open\"")]
    private static partial Regex OpenPattern();

    [GeneratedRegex("data-testid=\"guide-not-yours\"")]
    private static partial Regex NotYoursPattern();

    [GeneratedRegex("data-testid=\"guide-section\"")]
    private static partial Regex SectionPattern();

    [GeneratedRegex("<a\\s[^>]*href=\"(/[^/\"][^\"]*|/)\"")]
    private static partial Regex HrefPattern();
}