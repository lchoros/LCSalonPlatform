using System.Net;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Salon.Core.Catalog;
using Salon.Core.Staff;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Booking;

/// <summary>
/// "Book with Anna" from the team page (ADR 0109): <c>/book?staff={id}</c> lists only what that person offers, at their
/// own price, says so in one line with a way to clear it, and every service link opens the time page with that person,
/// past the staff step (ADR 0104). Search, category tiles and pages keep the person. An id that is not a bookable person
/// of this salon is ignored quietly; without <c>staff=</c> nothing changes.
/// </summary>
[Collection(SharedDatabase.Name)]
public partial class BookWithStaffTests(SalonWebApplicationFactory factory) : IAsyncLifetime
{
    private const string HostA = "studio-20.localhost";
    private const string HostB = "salon-pl.localhost";

    private Tenant _studio = null!;
    private Tenant _polish = null!;
    private StaffMember _anna = null!;
    private StaffMember _tom = null!;
    private StaffMember _left = null!;
    private StaffMember _owner = null!;
    private StaffMember _kasia = null!;
    private ServiceCategory _nails = null!;

    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        _studio = await factory.CreateTenantAsync("studio-20", name: "Studio 20");
        _polish = await factory.CreateTenantAsync("salon-pl", "pl-PL", "PLN", "Salon PL");

        await using (var scope = factory.CreateTenantScope(_studio.Id))
        {
            var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
            var now = SystemClock.Instance.GetCurrentInstant();
            _anna = new StaffMember { DisplayName = "Anna Kowalska", SortOrder = 1, CreatedAt = now };
            _tom = new StaffMember { DisplayName = "Tom Reed", SortOrder = 2, CreatedAt = now };
            _left = new StaffMember { DisplayName = "Zoe Left", SortOrder = 3, CreatedAt = now, IsActive = false };
            _owner = new StaffMember { DisplayName = "Olivia Owner", SortOrder = 4, CreatedAt = now, IsBookable = false };
            db.StaffMembers.AddRange(_anna, _tom, _left, _owner);
            var hair = new ServiceCategory { Name = "Hair", SortOrder = 1 };
            _nails = new ServiceCategory { Name = "Nails", SortOrder = 2 };
            db.ServiceCategories.AddRange(hair, _nails);
            // Fifteen services, so the list has a search, tiles and two pages (ADR 0032); Anna does all but the beard trim.
            List<Service> services =
            [
                Service("Cut", 20m, 1, hair.Id),
                Service("Beard trim", 15m, 2, hair.Id),
                .. Enumerable.Range(3, 9).Select(i => Service($"Hair style {i:00}", 40m, i, hair.Id)),
                Service("Manicure", 25m, 20, _nails.Id),
                Service("Pedicure", 30m, 21, _nails.Id),
                Service("Gel nails", 35m, 22, _nails.Id),
                Service("Nail art", 10m, 23, _nails.Id),
            ];
            db.Services.AddRange(services);
            db.StaffServiceOverrides.AddRange(
                new StaffServiceOverride { StaffMemberId = _anna.Id, ServiceId = services[1].Id, Offers = false },
                new StaffServiceOverride { StaffMemberId = _anna.Id, ServiceId = services[0].Id, Price = 30m });
            await db.SaveChangesAsync();
        }

        await using (var scope = factory.CreateTenantScope(_polish.Id))
        {
            var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
            _kasia = new StaffMember { DisplayName = "Kasia Nowak", SortOrder = 1, CreatedAt = SystemClock.Instance.GetCurrentInstant() };
            db.StaffMembers.Add(_kasia);
            db.Services.Add(new Service { Name = "Strzyżenie", Duration = Duration.FromMinutes(30), Price = 80m, Currency = "PLN", SortOrder = 1 });
            await db.SaveChangesAsync();
        }
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Booking_with_a_person_lists_only_what_they_offer_and_says_so()
    {
        using var client = factory.ClientFor(HostA);

        var first = await GetAsync(client, $"/book?staff={_anna.Id}");
        var second = await GetAsync(client, $"/book?staff={_anna.Id}&page=2");

        first.ShouldContain("data-testid=\"booking-with\"");
        first.ShouldContain("Booking with Anna");
        first.ShouldContain("<a href=\"/book\" class=\"btn-link px-0\" data-testid=\"booking-with-clear\">show all</a>");
        ServiceNames(first).Count.ShouldBe(12);
        ServiceNames(second).Count.ShouldBe(2);
        ServiceNames(first).Concat(ServiceNames(second)).ShouldNotContain("Beard trim");
        (await GetAsync(client, $"/book?staff={_tom.Id}&q=beard")).ShouldContain("data-testid=\"book-service\"", Case.Sensitive, "Tom does beards");
    }

    [Fact]
    public async Task Every_service_link_opens_the_time_page_with_that_person_at_their_own_price()
    {
        using var client = factory.ClientFor(HostA);

        var html = await GetAsync(client, $"/book?staff={_anna.Id}");

        var links = ServiceLinks(html);
        links.Count.ShouldBe(12);
        links.ShouldAllBe(link => Regex.IsMatch(link, $"^/book/[0-9a-f-]{{36}}\\?staff={_anna.Id}$"));
        // Anna charges £30 for a cut where Tom charges £20: with her, the price is hers, not "from".
        PriceOf(html, "Cut").ShouldBe("£30.00");
        PriceOf(await GetAsync(client, "/book"), "Cut").ShouldBe("from £20.00");
    }

    [Fact]
    public async Task Search_tiles_and_pages_keep_the_person()
    {
        using var client = factory.ClientFor(HostA);

        var html = await GetAsync(client, $"/book?staff={_anna.Id}");

        html.ShouldContain($"<input type=\"hidden\" name=\"staff\" value=\"{_anna.Id}\" />");
        TileLinks(html).ShouldNotBeEmpty();
        TileLinks(html).ShouldAllBe(link => link.Contains($"staff={_anna.Id}"));
        PageLinks(html).ShouldNotBeEmpty();
        PageLinks(html).ShouldAllBe(link => link.Contains($"staff={_anna.Id}"));

        var nails = await GetAsync(client, $"/book?category={_nails.Id}&staff={_anna.Id}");
        ServiceNames(nails).ShouldBe(["Manicure", "Pedicure", "Gel nails", "Nail art"]);
        ServiceLinks(nails).ShouldAllBe(link => link.EndsWith($"?staff={_anna.Id}"));

        var beard = await GetAsync(client, $"/book?q=beard&staff={_anna.Id}");
        beard.ShouldContain("data-testid=\"no-match\"");
        beard.ShouldContain($"href=\"/book?staff={_anna.Id}\" class=\"btn btn-secondary\" data-testid=\"no-match-clear\"");
    }

    [Fact]
    public async Task Without_a_person_the_list_is_as_before()
    {
        using var client = factory.ClientFor(HostA);

        var html = await GetAsync(client, "/book");

        html.ShouldNotContain("data-testid=\"booking-with\"");
        ServiceNames(html).ShouldContain("Beard trim");
        ServiceLinks(html).ShouldAllBe(link => Regex.IsMatch(link, "^/book/[0-9a-f-]{36}/staff$"));
        PageLinks(html).ShouldNotBeEmpty();
        PageLinks(html).ShouldAllBe(link => !link.Contains("staff="));
    }

    [Fact]
    public async Task Someone_who_is_not_a_bookable_person_of_this_salon_filters_nothing()
    {
        using var client = factory.ClientFor(HostA);
        var plain = ServiceLinks(await GetAsync(client, "/book"));

        foreach (var staff in new[] { _kasia.Id.ToString(), _left.Id.ToString(), _owner.Id.ToString(), Guid.CreateVersion7().ToString(), "not-a-person", "any" })
        {
            var html = await GetAsync(client, $"/book?staff={staff}");

            html.ShouldNotContain("data-testid=\"booking-with\"", Case.Sensitive, staff);
            ServiceLinks(html).ShouldBe(plain, staff);
            html.ShouldNotContain($"staff={staff}", Case.Sensitive, staff);
        }
    }

    [Fact]
    public async Task The_polish_salon_says_it_in_polish()
    {
        using var client = factory.ClientFor(HostB);

        var html = await GetAsync(client, $"/book?staff={_kasia.Id}");

        html.ShouldContain("Rezerwujesz u: Kasia");
        html.ShouldContain("data-testid=\"booking-with-clear\">pokaż wszystkie</a>");
        ServiceLinks(html).ShouldAllBe(link => link.EndsWith($"?staff={_kasia.Id}"));
    }

    private static Service Service(string name, decimal price, int sortOrder, Guid categoryId)
        => new() { Name = name, Duration = Duration.FromMinutes(30), Price = price, Currency = "GBP", SortOrder = sortOrder, CategoryId = categoryId };

    private static async Task<string> GetAsync(HttpClient client, string path)
    {
        var response = await client.GetAsync(new Uri(path, UriKind.Relative));
        response.StatusCode.ShouldBe(HttpStatusCode.OK, path);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    private static List<string> ServiceNames(string html) => [.. NamePattern().Matches(html).Select(m => m.Groups["name"].Value)];

    private static List<string> ServiceLinks(string html) => [.. LinkPattern().Matches(html).Select(m => m.Groups["href"].Value)];

    private static List<string> TileLinks(string html) => [.. TilePattern().Matches(html).Select(m => m.Groups["href"].Value)];

    private static List<string> PageLinks(string html) => [.. PagePattern().Matches(html).Select(m => m.Groups["href"].Value)];

    private static string PriceOf(string html, string name)
    {
        var at = html.IndexOf($"<span class=\"block font-semibold leading-snug\">{name}</span>", StringComparison.Ordinal);
        at.ShouldBeGreaterThanOrEqualTo(0, name);
        return PricePattern().Match(html, at).Groups["price"].Value;
    }

    [GeneratedRegex("data-testid=\"book-service\"[^>]*>[\\s\\S]*?<span class=\"block font-semibold leading-snug\">(?<name>[^<]+)</span>")]
    private static partial Regex NamePattern();

    [GeneratedRegex("<a href=\"(?<href>[^\"]+)\" data-testid=\"book-service\"")]
    private static partial Regex LinkPattern();

    [GeneratedRegex("<a (?:aria-label=\"[^\"]*\" )?href=\"(?<href>[^\"]+)\"[^>]*data-testid=\"filter-tile\"")]
    private static partial Regex TilePattern();

    [GeneratedRegex("<a href=\"(?<href>[^\"]+)\" rel=\"(?:prev|next)\" class=\"pager-link\"")]
    private static partial Regex PagePattern();

    [GeneratedRegex("data-testid=\"service-price\"[^>]*>(?<price>[^<]+)</span>")]
    private static partial Regex PricePattern();
}