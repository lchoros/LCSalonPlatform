using System.Net;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Salon.Core.Catalog;
using Salon.Core.Clients;
using Salon.Core.Identity;
using Salon.Core.Products;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Home;

/// <summary>
/// Search as you type on the back office (ADR 0116): the desk types names all day, so every admin search that already
/// swaps the part that changed (ADR 0103) follows the field as it is typed in, the way <c>/book</c> does (ADR 0114).
/// The switch is the class <c>is-live</c> on the search form; a search left out (it does not swap) keeps the plain form.
/// </summary>
[Collection(SharedDatabase.Name)]
public partial class AdminLiveSearchTests(SalonWebApplicationFactory factory) : IAsyncLifetime
{
    private const string Host = "studio-20.localhost";

    private Tenant _studio = null!;
    private Guid _clientId;

    /// <summary>Studio 20 with one service, one product and one client, so each list shows its search.</summary>
    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        _studio = await factory.CreateTenantAsync("studio-20", name: "Studio 20");

        await using var scope = factory.CreateTenantScope(_studio.Id);
        var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
        var now = SystemClock.Instance.GetCurrentInstant();
        db.Services.Add(new Service { Name = "Cut & blow-dry", Currency = "GBP", Duration = Duration.FromMinutes(45), Price = 45m, SortOrder = 1 });
        db.Products.Add(new Product { Name = "Shampoo 250 ml", Currency = "GBP", RetailPrice = 12.5m, StockOnHand = 4 });
        var client = new Client { FirstName = "Olivia", LastName = "Hart", CreatedAt = now, UpdatedAt = now };
        db.Clients.Add(client);
        await db.SaveChangesAsync();
        _clientId = client.Id;
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Theory]
    [InlineData("/admin/clients", "client-search-form")]
    [InlineData("/admin/services", "search-form")]
    [InlineData("/admin/products", "search-form")]
    [InlineData("/admin/payments/vouchers", "search-form")]
    [InlineData("/admin/appointments/new", "client-search-form")]
    public async Task An_admin_search_that_swaps_follows_the_field_as_it_is_typed_in(string path, string form)
    {
        using var client = await factory.SignedInClientAsync(Host, _studio.Id, Role.Owner);

        var page = await GetAsync(client, path);

        var tag = FormTag(page, form);
        tag.ShouldContain(" data-swap", Case.Sensitive, $"{path}: a live search is a swapping search (ADR 0103)");
        Classes(tag).ShouldContain("is-live", $"{path} searches as you type");
    }

    [Fact]
    public async Task The_merge_search_does_not_swap_and_stays_a_plain_form()
    {
        using var client = await factory.SignedInClientAsync(Host, _studio.Id, Role.Owner);

        var page = await GetAsync(client, $"/admin/clients/{_clientId}/merge");

        var tag = FormTag(page, "merge-search-form");
        tag.ShouldNotContain("data-swap");
        Classes(tag).ShouldNotContain("is-live");
    }

    [Fact]
    public async Task A_typed_client_search_with_no_match_says_what_was_searched()
    {
        using var client = await factory.SignedInClientAsync(Host, _studio.Id, Role.Owner);

        var page = await GetAsync(client, "/admin/clients?q=zzz");

        page.ShouldContain("data-testid=\"empty-state\"");
        page.ShouldContain("No clients match “zzz”.");
        page.ShouldNotContain("data-testid=\"client-row\"");
    }

    /// <summary>The opening tag of the form with the given test id.</summary>
    private static string FormTag(string html, string testId)
    {
        var tags = FormTags().Matches(html).Select(m => m.Value).Where(t => t.Contains($"data-testid=\"{testId}\"", StringComparison.Ordinal)).ToList();
        tags.Count.ShouldBe(1, $"one form {testId}");
        return tags[0];
    }

    private static string[] Classes(string tag)
    {
        var match = ClassAttribute().Match(tag);
        return match.Success ? match.Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries) : [];
    }

    private static async Task<string> GetAsync(HttpClient client, string path)
    {
        var response = await client.GetAsync(new Uri(path, UriKind.Relative));
        response.StatusCode.ShouldBe(HttpStatusCode.OK, path);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    [GeneratedRegex("<form\\b[^>]*>")]
    private static partial Regex FormTags();

    [GeneratedRegex("\\sclass=\"([^\"]*)\"")]
    private static partial Regex ClassAttribute();
}