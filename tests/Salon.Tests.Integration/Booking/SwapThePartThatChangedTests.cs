using System.Net;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Salon.Core.Catalog;
using Salon.Core.Identity;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Booking;

/// <summary>
/// Swapping the part that changed (ADR 0103). A category tile, a search or a page on <c>/book</c> (and the lists and
/// day arrows of the admin) is still a plain link or GET form; with script, <c>swap-part.js</c> fetches the same
/// address and puts only what changed into the page. So the address must answer the script's fetch exactly as it
/// answers a page load, every control it may take over must say so (<c>data-swap</c>), and every page must carry the
/// one module with its words for screen readers in the salon's language.
/// </summary>
[Collection(SharedDatabase.Name)]
public partial class SwapThePartThatChangedTests(SalonWebApplicationFactory factory) : IAsyncLifetime
{
    private const string HostA = "studio-20.localhost";
    private const string HostB = "salon-pl.localhost";

    private Tenant _studio = null!;
    private Guid _browsId;

    /// <summary>Studio 20: eleven hair services and three brow services, so the list has tiles, a search and two pages.</summary>
    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        _studio = await factory.CreateTenantAsync("studio-20", name: "Studio 20");
        await factory.CreateTenantAsync("salon-pl", "pl-PL", "PLN", "Salon PL");

        await using var scope = factory.CreateTenantScope(_studio.Id);
        var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
        var hair = new ServiceCategory { Name = "Hair", SortOrder = 1 };
        var brows = new ServiceCategory { Name = "Brows", SortOrder = 2 };
        db.ServiceCategories.AddRange(hair, brows);
        var order = 0;
        for (var i = 1; i <= 11; i++)
        {
            db.Services.Add(Service($"Hair {i:00}", hair.Id, ++order));
        }

        for (var i = 1; i <= 3; i++)
        {
            db.Services.Add(Service($"Brows {i:00}", brows.Id, ++order));
        }

        await db.SaveChangesAsync();
        _browsId = brows.Id;
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task A_category_tile_fetched_by_the_script_and_followed_as_a_link_gives_the_same_list()
    {
        using var client = factory.ClientFor(HostA);
        var path = $"/book?category={_browsId}";

        var followed = await MainAsync(client, Plain(path));
        var fetched = await MainAsync(client, AsTheScriptAsks(path));

        fetched.ShouldBe(followed, "the script swaps in exactly what a page load would show");
        fetched.ShouldContain($"aria-current=\"true\" data-testid=\"filter-tile\" data-key=\"{_browsId}\">Brows<");
        Count(fetched, "data-testid=\"book-service\"").ShouldBe(3);
        fetched.ShouldContain(">Brows 01<");
        fetched.ShouldNotContain(">Hair 01<");
        fetched.ShouldNotContain("data-testid=\"pager\"", Case.Sensitive, "three services fit one page");
    }

    [Theory]
    [InlineData("/book?page=2", ">Brows 03<", "data-page=\"2\" data-pages=\"2\"")]
    [InlineData("/book?q=brows+02", ">Brows 02<", "value=\"brows 02\"")]
    public async Task A_page_and_a_search_fetched_by_the_script_give_what_a_page_load_gives(string path, string shown, string marker)
    {
        using var client = factory.ClientFor(HostA);

        var followed = await MainAsync(client, Plain(path));
        var fetched = await MainAsync(client, AsTheScriptAsks(path));

        fetched.ShouldBe(followed);
        fetched.ShouldContain(shown);
        fetched.ShouldContain(marker);
    }

    [Fact]
    public async Task The_list_controls_on_book_are_marked_and_the_page_carries_the_one_module_in_its_language()
    {
        using var english = factory.ClientFor(HostA);
        var page = await GetAsync(english, "/book");

        page.ShouldContain("data-testid=\"filter-tiles\" data-swap>");
        page.ShouldContain("data-testid=\"search-form\" data-swap>");
        page.ShouldContain("data-pages=\"2\" data-swap>");
        page.ShouldContain("<script type=\"module\" src=\"/js/swap-part.js?v=");
        page.ShouldContain("data-swap-said=\"Updated.\"");
        InlineScript().IsMatch(page).ShouldBeFalse("no inline script (CSP)");

        using var polish = factory.ClientFor(HostB);
        (await GetAsync(polish, "/book")).ShouldContain("data-swap-said=\"Zaktualizowano.\"");
    }

    [Theory]
    [InlineData("/admin/services", "data-testid=\"search-form\" data-swap>")]
    [InlineData("/admin/services", "data-testid=\"filter-tiles\" data-swap>")]
    [InlineData("/admin/clients", "data-testid=\"client-search-form\" data-swap")]
    [InlineData("/admin/appointments", "class=\"cal-bar-nav\" data-swap>")]
    [InlineData("/admin/appointments/new", "data-testid=\"client-search-form\" data-swap>")]
    [InlineData("/admin/appointments/new", "data-testid=\"slot-form\" data-swap>")]
    [InlineData("/admin/payments/cash-up", "class=\"flex items-center gap-2\" data-swap>")]
    [InlineData("/admin/reports", "data-testid=\"presets\" data-swap>")]
    [InlineData("/admin/reports", "data-testid=\"period-form\" data-swap>")]
    public async Task The_admin_lists_and_day_arrows_are_marked_for_swapping(string path, string marked)
    {
        using var client = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);

        var page = await GetAsync(client, path);

        page.ShouldContain(marked);
        page.ShouldContain("<script type=\"module\" src=\"/js/swap-part.js?v=");
    }

    [Fact]
    public async Task The_day_list_arrows_fetched_by_the_script_give_what_a_page_load_gives()
    {
        using var client = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        const string path = "/admin/appointments?date=2026-12-02";

        var followed = await MainAsync(client, Plain(path));
        var fetched = await MainAsync(client, AsTheScriptAsks(path));

        fetched.ShouldBe(followed);
        fetched.ShouldContain("datetime=\"2026-12-02\"");
        fetched.ShouldContain("href=\"/admin/appointments?date=2026-12-03\"");
    }

    private static Service Service(string name, Guid categoryId, int sortOrder)
        => new() { Name = name, Currency = "GBP", Duration = Duration.FromMinutes(30), Price = 20m, SortOrder = sortOrder, CategoryId = categoryId };

    private static HttpRequestMessage Plain(string path) => new(HttpMethod.Get, new Uri(path, UriKind.Relative));

    /// <summary>What <c>swap-part.js</c> sends: a same-origin fetch that asks for HTML, as the browser marks it.</summary>
    private static HttpRequestMessage AsTheScriptAsks(string path)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, new Uri(path, UriKind.Relative));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/html"));
        request.Headers.Add("Sec-Fetch-Mode", "cors");
        request.Headers.Add("Sec-Fetch-Dest", "empty");
        return request;
    }

    /// <summary>The page's <c>main</c>, the part the script compares and swaps; the answer must be a page, not a redirect.</summary>
    private static async Task<string> MainAsync(HttpClient client, HttpRequestMessage request)
    {
        using (request)
        {
            var response = await client.SendAsync(request);
            response.StatusCode.ShouldBe(HttpStatusCode.OK, request.RequestUri?.ToString());
            response.Content.Headers.ContentType?.MediaType.ShouldBe("text/html");
            var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
            var start = html.IndexOf("<main", StringComparison.Ordinal);
            var end = html.IndexOf("</main>", StringComparison.Ordinal);
            start.ShouldBeGreaterThanOrEqualTo(0);
            end.ShouldBeGreaterThan(start);
            return html[start..end];
        }
    }

    private static async Task<string> GetAsync(HttpClient client, string path)
    {
        var response = await client.GetAsync(new Uri(path, UriKind.Relative));
        response.StatusCode.ShouldBe(HttpStatusCode.OK, path);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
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

    [GeneratedRegex("<script(?![^>]*\\ssrc=)", RegexOptions.IgnoreCase)]
    private static partial Regex InlineScript();
}