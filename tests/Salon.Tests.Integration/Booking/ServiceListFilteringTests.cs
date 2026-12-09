using System.Net;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Salon.Core.Catalog;
using Salon.Core.Identity;
using Salon.Core.Staff;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Booking;

/// <summary>
/// Filtering the public service list (ADR 0114): every tile counts what it holds under the current search and person,
/// whichever tile is chosen, and keeps its place when it holds nothing; a chosen category shows its services under
/// the headings of its subcategories, on one page up to <c>ServiceChoice.WholeCategoryLimit</c> entries; an empty
/// search names what was searched and offers the ways out; search as you type is switched on for <c>/book</c> only.
/// </summary>
[Collection(SharedDatabase.Name)]
public partial class ServiceListFilteringTests(SalonWebApplicationFactory factory) : IAsyncLifetime
{
    private const string HostA = "studio-20.localhost";
    private const string HostB = "salon-pl.localhost";

    private Tenant _studio = null!;
    private Guid _hairId;
    private Guid _womenId;
    private Guid _menId;
    private Guid _browsId;
    private StaffMember _anna = null!;

    /// <summary>
    /// Studio 20, seventeen services: Hair holds two of its own, eight under Women and four under Men (fourteen, more
    /// than a page of twelve); Brows holds three. "Ladies cut 01" and "Brow tint" are popular. Anna does neither the
    /// men's cuts nor the brow wax. The Polish salon: nine services under "Włosy" and one under "Brwi".
    /// </summary>
    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        _studio = await factory.CreateTenantAsync("studio-20", name: "Studio 20");
        var polish = await factory.CreateTenantAsync("salon-pl", "pl-PL", "PLN", "Salon PL");

        await using (var scope = factory.CreateTenantScope(_studio.Id))
        {
            var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
            var hair = new ServiceCategory { Name = "Hair", SortOrder = 1 };
            var women = new ServiceCategory { Name = "Women", SortOrder = 1, ParentId = hair.Id };
            var men = new ServiceCategory { Name = "Men", SortOrder = 2, ParentId = hair.Id };
            var brows = new ServiceCategory { Name = "Brows", SortOrder = 2 };
            db.ServiceCategories.AddRange(hair, women, men, brows);
            _anna = new StaffMember { DisplayName = "Anna Kowalska", SortOrder = 1, CreatedAt = SystemClock.Instance.GetCurrentInstant() };
            db.StaffMembers.Add(_anna);

            // Filed so that the catalogue order puts the subcategories' services between the parent's own: the
            // headings, not the sort order, put the parent's own first.
            var order = 0;
            db.Services.Add(Service("Hair consultation", hair.Id, ++order));
            for (var i = 1; i <= 8; i++)
            {
                var ladies = Service($"Ladies cut {i:00}", women.Id, ++order);
                ladies.IsPopular = i == 1;
                db.Services.Add(ladies);
            }

            var notAnna = new List<Service>();
            for (var i = 1; i <= 4; i++)
            {
                notAnna.Add(Service($"Gents cut {i:00}", men.Id, ++order));
            }

            db.Services.Add(Service("Fringe trim", hair.Id, ++order));
            var tint = Service("Brow tint", brows.Id, ++order);
            tint.IsPopular = true;
            db.Services.AddRange([tint, Service("Brow lamination", brows.Id, ++order)]);
            notAnna.Add(Service("Brow wax", brows.Id, ++order));
            db.Services.AddRange(notAnna);
            db.StaffServiceOverrides.AddRange(notAnna.Select(s => new StaffServiceOverride { StaffMemberId = _anna.Id, ServiceId = s.Id, Offers = false }));
            await db.SaveChangesAsync();
            (_hairId, _womenId, _menId, _browsId) = (hair.Id, women.Id, men.Id, brows.Id);
        }

        await using (var scope = factory.CreateTenantScope(polish.Id))
        {
            var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
            var hair = new ServiceCategory { Name = "Włosy", SortOrder = 1 };
            var brows = new ServiceCategory { Name = "Brwi", SortOrder = 2 };
            db.ServiceCategories.AddRange(hair, brows);
            for (var i = 1; i <= 10; i++)
            {
                var service = Service($"Usługa {i}", i == 10 ? brows.Id : hair.Id, i);
                service.Currency = "PLN";
                db.Services.Add(service);
            }

            await db.SaveChangesAsync();
        }
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Every_tile_counts_what_it_holds_and_says_it_in_its_name()
    {
        using var client = factory.ClientFor(HostA);

        var page = await GetAsync(client, "/book");

        TileCount(page, "all").ShouldBe((17, "All, 17 services"));
        TileCount(page, "popular").ShouldBe((2, "Popular, 2 services"));
        TileCount(page, _hairId.ToString()).ShouldBe((14, "Hair, 14 services"));
        TileCount(page, _browsId.ToString()).ShouldBe((3, "Brows, 3 services"));

        using var polish = factory.ClientFor(HostB);
        var polishPage = await GetAsync(polish, "/book");
        polishPage.ShouldContain("aria-label=\"Włosy, usługi: 9\"");
        polishPage.ShouldContain("aria-label=\"Brwi, 1 usługa\"");
    }

    [Fact]
    public async Task Counts_follow_the_search_whichever_tile_is_chosen_and_a_tile_with_none_stays()
    {
        using var client = factory.ClientFor(HostA);

        foreach (var path in new[] { "/book?q=cut", $"/book?category={_browsId}&q=cut", $"/book?category={_womenId}&q=cut", "/book?category=popular&q=cut" })
        {
            var page = await GetAsync(client, path);

            TileCount(page, "all").Count.ShouldBe(12, path);
            TileCount(page, "popular").Count.ShouldBe(1, path);
            TileCount(page, _hairId.ToString()).Count.ShouldBe(12, path);
            TileCount(page, _browsId.ToString()).ShouldBe((0, "Brows, 0 services"), path + ": a tile that holds nothing keeps its place");
        }

        var women = await GetAsync(client, $"/book?category={_womenId}&q=cut");
        PillCount(women, "all").ShouldBe((12, "All Hair, 12 services"));
        PillCount(women, _womenId.ToString()).ShouldBe((8, "Women, 8 services"));
        PillCount(women, _menId.ToString()).ShouldBe((4, "Men, 4 services"));
    }

    [Fact]
    public async Task Counts_follow_the_person_the_list_is_booked_with()
    {
        using var client = factory.ClientFor(HostA);

        var page = await GetAsync(client, $"/book?category={_hairId}&staff={_anna.Id}");

        TileCount(page, "all").Count.ShouldBe(12, "Anna does neither the four men's cuts nor the brow wax");
        TileCount(page, _hairId.ToString()).Count.ShouldBe(10);
        TileCount(page, _browsId.ToString()).Count.ShouldBe(2);
        PillCount(page, _womenId.ToString()).Count.ShouldBe(8);
        page.ShouldNotContain($"data-key=\"{_menId}\"", Case.Sensitive, "a subcategory Anna offers nothing in is not offered, as before");
    }

    [Fact]
    public async Task A_chosen_category_shows_its_own_services_first_then_each_subcategory_under_a_heading_on_one_page()
    {
        using var client = factory.ClientFor(HostA);

        var page = await GetAsync(client, $"/book?category={_hairId}");

        Count(page, "data-testid=\"book-service\"").ShouldBe(14, "fourteen entries, more than a page of twelve, on one page");
        page.ShouldNotContain("data-testid=\"pager\"");
        Headings(page).ShouldBe(["Women", "Men"]);
        page.ShouldContain("<h2 class=\"subgroup-heading\" data-testid=\"service-subheading\">Women</h2>");
        Order(page, ">Hair consultation<", ">Fringe trim<", "data-testid=\"service-subheading\">Women<", ">Ladies cut 01<", ">Ladies cut 08<", "data-testid=\"service-subheading\">Men<", ">Gents cut 01<");
        page.ShouldContain("data-swap-summary data-testid=\"result-count\">14 services<", Case.Sensitive, "the status line has a count to announce without a pager");

        var searched = await GetAsync(client, $"/book?category={_hairId}&q=gents");
        Headings(searched).ShouldBe(["Men"], "a subcategory with nothing found has no heading");
    }

    [Theory]
    [InlineData("/book")]
    [InlineData("/book?q=cut")]
    [InlineData("/book?category=popular")]
    public async Task The_whole_list_and_popular_keep_one_list_without_headings(string path)
    {
        using var client = factory.ClientFor(HostA);

        Headings(await GetAsync(client, path)).ShouldBeEmpty(path);
    }

    [Fact]
    public async Task A_chosen_subcategory_has_no_headings_and_pages_as_before()
    {
        await AddWomenServicesAsync(10);
        using var client = factory.ClientFor(HostA);

        var page = await GetAsync(client, $"/book?category={_womenId}");

        Headings(page).ShouldBeEmpty();
        Count(page, "data-testid=\"book-service\"").ShouldBe(12);
        page.ShouldContain("data-testid=\"pager-summary\">1 to 12 of 18<");
        page.ShouldNotContain("data-testid=\"result-count\"", Case.Sensitive, "the pager's summary is the count to announce");
    }

    [Theory]
    [InlineData(26, 40, false)]
    [InlineData(27, 41, true)]
    public async Task A_category_under_headings_fits_one_page_up_to_the_limit_and_pages_above_it(int added, int entries, bool paged)
    {
        await AddWomenServicesAsync(added);
        using var client = factory.ClientFor(HostA);

        var page = await GetAsync(client, $"/book?category={_hairId}");

        if (paged)
        {
            Count(page, "data-testid=\"book-service\"").ShouldBe(12);
            page.ShouldContain($"data-testid=\"pager-summary\">1 to 12 of {entries}<");
            Headings(page).ShouldBe(["Women"], "page one holds the two of Hair's own and ten under Women");
            Headings(await GetAsync(client, $"/book?category={_hairId}&page=4")).ShouldBe(["Women", "Men"]);
        }
        else
        {
            Count(page, "data-testid=\"book-service\"").ShouldBe(entries);
            page.ShouldNotContain("data-testid=\"pager\"");
            Headings(page).ShouldBe(["Women", "Men"]);
        }
    }

    [Fact]
    public async Task An_empty_search_in_a_category_names_it_and_offers_to_clear_it_or_search_everything()
    {
        using var client = factory.ClientFor(HostA);

        var page = await GetAsync(client, $"/book?category={_browsId}&q=cut");

        page.ShouldContain("data-testid=\"no-match\"");
        page.ShouldContain("No services match.");
        page.ShouldContain("data-testid=\"no-match-search\">You searched for “cut” in Brows.<");
        page.ShouldContain($"href=\"/book?category={_browsId}\" class=\"btn btn-secondary\" data-testid=\"no-match-clear\">Clear search<");
        page.ShouldContain("href=\"/book?q=cut\" class=\"btn btn-secondary\" data-testid=\"no-match-everywhere\">Search all services<");
        page.ShouldNotContain("data-testid=\"show-all\"");
    }

    [Fact]
    public async Task An_empty_search_of_the_whole_list_offers_only_to_clear_it_and_keeps_the_person()
    {
        using var client = factory.ClientFor(HostA);

        var page = await GetAsync(client, $"/book?q=zzz&staff={_anna.Id}");

        page.ShouldContain("data-testid=\"no-match-search\">You searched for “zzz”.<");
        page.ShouldContain($"href=\"/book?staff={_anna.Id}\" class=\"btn btn-secondary\" data-testid=\"no-match-clear\">Clear search<");
        page.ShouldNotContain("data-testid=\"no-match-everywhere\"");
    }

    [Fact]
    public async Task Search_as_you_type_is_on_for_book_and_the_admin_list_and_counts_for_book_only()
    {
        using var visitor = factory.ClientFor(HostA);
        var book = await GetAsync(visitor, "/book");
        book.ShouldContain("class=\"search-box is-live\" data-testid=\"search-form\" data-swap>");

        // The admin service list searches as you type too since ADR 0116; its tiles still carry no counts.
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        var admin = await GetAsync(owner, "/admin/services");
        admin.ShouldContain("class=\"search-box is-live\" data-testid=\"search-form\" data-swap>");
        admin.ShouldNotContain("tile-count");
        admin.ShouldNotContain("aria-label=\"All");
        admin.ShouldContain("data-key=\"all\">All</a>", Case.Sensitive, "an admin tile is as it was");
        admin.ShouldNotContain("data-swap-summary");
    }

    private async Task AddWomenServicesAsync(int count)
    {
        await using var scope = factory.CreateTenantScope(_studio.Id);
        var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
        for (var i = 1; i <= count; i++)
        {
            db.Services.Add(Service($"Ladies extra {i:00}", _womenId, 100 + i));
        }

        await db.SaveChangesAsync();
    }

    private static Service Service(string name, Guid categoryId, int sortOrder)
        => new() { Name = name, Currency = "GBP", Duration = Duration.FromMinutes(30), Price = 20m, SortOrder = sortOrder, CategoryId = categoryId };

    private static (int Count, string Name) TileCount(string html, string key) => Tile(html, "filter-tile", key);

    private static (int Count, string Name) PillCount(string html, string key) => Tile(html, "subfilter-tile", key);

    private static (int Count, string Name) Tile(string html, string testId, string key)
    {
        var match = Regex.Match(html, $"<a aria-label=\"(?<name>[^\"]+)\"[^>]*data-testid=\"{testId}\" data-key=\"{Regex.Escape(key)}\">[^<]+<span class=\"tile-count\" data-count=\"(?<count>\\d+)\" aria-hidden=\"true\"></span></a>");
        match.Success.ShouldBeTrue($"no {testId} {key} with a count");
        return (int.Parse(match.Groups["count"].Value, System.Globalization.CultureInfo.InvariantCulture), match.Groups["name"].Value);
    }

    private static List<string> Headings(string html) => [.. HeadingPattern().Matches(html).Select(m => m.Groups["name"].Value)];

    private static void Order(string html, params string[] texts)
    {
        var at = -1;
        foreach (var text in texts)
        {
            var next = html.IndexOf(text, StringComparison.Ordinal);
            next.ShouldBeGreaterThan(at, $"'{text}' comes after what came before it");
            at = next;
        }
    }

    private static int Count(string html, string text)
    {
        var count = 0;
        for (var at = html.IndexOf(text, StringComparison.Ordinal); at >= 0; at = html.IndexOf(text, at + text.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

    private static async Task<string> GetAsync(HttpClient client, string path)
    {
        var response = await client.GetAsync(new Uri(path, UriKind.Relative));
        response.StatusCode.ShouldBe(HttpStatusCode.OK, path);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    [GeneratedRegex("data-testid=\"service-subheading\">(?<name>[^<]+)<")]
    private static partial Regex HeadingPattern();
}