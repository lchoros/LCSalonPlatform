using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Salon.Core.Catalog;
using Salon.Core.Identity;
using Salon.Core.Payments;
using Salon.Core.Products;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Services.Payments;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Home;

/// <summary>
/// Counts on the filter tiles of the back office's lists (ADR 0126), the way <c>/book</c> has them (ADR 0114): every
/// tile of the services, products and vouchers lists says how many rows it would list under the current search,
/// whichever tile is chosen; one that would list nothing stays, still a link; the name says it in words in both
/// languages; another salon's rows are never counted.
/// </summary>
[Collection(SharedDatabase.Name)]
public class AdminTileCountsTests(SalonWebApplicationFactory factory) : IAsyncLifetime
{
    private const string HostA = "studio-20.localhost";
    private const string HostB = "salon-pl.localhost";

    private Tenant _studio = null!;
    private Tenant _polish = null!;
    private Guid _hairId;
    private Guid _nailsId;
    private string _refundedCode = string.Empty;

    /// <summary>
    /// Studio 20: Hair holds "Cut &amp; blow-dry" and, under Women, "Ladies cut" and "Ladies colour"; Nails holds
    /// "Manicure" and "Gel manicure"; "Retired perm" has no category. Two products in use (the shampoo is low), two no
    /// longer used; three vouchers, one of them refunded. The Polish salon has rows with the same words everywhere, so
    /// a count that crossed salons would show.
    /// </summary>
    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        _studio = await factory.CreateTenantAsync("studio-20", name: "Studio 20");
        _polish = await factory.CreateTenantAsync("salon-pl", "pl-PL", "PLN", "Salon PL");

        await using (var scope = factory.CreateTenantScope(_studio.Id))
        {
            var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
            var hair = new ServiceCategory { Name = "Hair", SortOrder = 1 };
            var women = new ServiceCategory { Name = "Women", SortOrder = 1, ParentId = hair.Id };
            var nails = new ServiceCategory { Name = "Nails", SortOrder = 2 };
            db.ServiceCategories.AddRange(hair, women, nails);
            db.Services.AddRange(
                Service("Cut & blow-dry", hair.Id, 1),
                Service("Ladies cut", women.Id, 2),
                Service("Ladies colour", women.Id, 3),
                Service("Manicure", nails.Id, 4),
                Service("Gel manicure", nails.Id, 5),
                Service("Retired perm", null, 6, active: false));
            db.Products.AddRange(
                Product("Shampoo 250 ml", onHand: 2, active: true),
                Product("Conditioner 250 ml", onHand: 9, active: true),
                Product("Old shampoo", onHand: 1, active: false),
                Product("Old hairspray", onHand: 0, active: false));
            await db.SaveChangesAsync();
            (_hairId, _nailsId) = (hair.Id, nails.Id);
        }

        await using (var scope = factory.CreateTenantScope(_polish.Id))
        {
            var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
            var hair = new ServiceCategory { Name = "Włosy", SortOrder = 1 };
            var nails = new ServiceCategory { Name = "Paznokcie", SortOrder = 2 };
            db.ServiceCategories.AddRange(hair, nails);
            for (var i = 1; i <= 4; i++)
            {
                var service = Service($"Cut {i}", hair.Id, i);
                service.Currency = "PLN";
                db.Services.Add(service);
            }

            var manicure = Service("Manicure", nails.Id, 5);
            manicure.Currency = "PLN";
            db.Services.Add(manicure);
            for (var i = 1; i <= 3; i++)
            {
                var shampoo = Product($"Shampoo {i}", onHand: 0, active: true);
                shampoo.Currency = "PLN";
                db.Products.Add(shampoo);
            }

            await db.SaveChangesAsync();
        }

        await SellAsync(_studio.Id, 50m);
        await SellAsync(_studio.Id, 30m);
        var refunded = await SellAsync(_studio.Id, 20m);
        await InScopeAsync<IGiftVoucherService>(_studio.Id, s => s.RefundAsync(refunded.Id, PaymentMethod.Cash, null));
        _refundedCode = refunded.Code.Replace("-", string.Empty, StringComparison.Ordinal);
        for (var i = 0; i < 4; i++)
        {
            await SellAsync(_polish.Id, 100m);
        }
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Each_service_tile_counts_the_services_it_would_list_under_the_search()
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);

        var all = await GetAsync(owner, "/admin/services");
        Tile(all, "all").ShouldBe((6, "All, 6 services"));
        Tile(all, _hairId.ToString()).ShouldBe((3, "Hair, 3 services"), "a category counts its subcategories' services too");
        Tile(all, _nailsId.ToString()).ShouldBe((2, "Nails, 2 services"));

        // Under a search every tile counts what it would list with that search, whichever tile is chosen.
        foreach (var path in new[] { "/admin/services?q=cut", $"/admin/services?category={_nailsId}&q=cut" })
        {
            var cut = await GetAsync(owner, path);
            Tile(cut, "all").ShouldBe((2, "All, 2 services"), path);
            Tile(cut, _hairId.ToString()).ShouldBe((2, "Hair, 2 services"), path);
            Tile(cut, _nailsId.ToString()).ShouldBe((0, "Nails, 0 services"), path + ": a tile that would list nothing keeps its place");
            cut.ShouldContain($"href=\"/admin/services?category={_nailsId}&q=cut\"", Case.Sensitive, "and is still a link");
        }

        var gel = await GetAsync(owner, "/admin/services?q=gel");
        Tile(gel, _nailsId.ToString()).ShouldBe((1, "Nails, 1 service"));
    }

    [Fact]
    public async Task Each_product_tile_counts_the_products_it_would_list_under_the_search()
    {
        using var staff = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Staff);

        var all = await GetAsync(staff, "/admin/products");
        Tile(all, "in-use").ShouldBe((2, "All, 2 products"));
        Tile(all, "low").ShouldBe((1, "Low stock, 1 product"));
        Tile(all, "not-in-use").ShouldBe((2, "No longer used, 2 products"));

        var shampoo = await GetAsync(staff, "/admin/products?show=low&q=shampoo");
        Tile(shampoo, "in-use").Count.ShouldBe(1);
        Tile(shampoo, "low").Count.ShouldBe(1);
        Tile(shampoo, "not-in-use").Count.ShouldBe(1);

        var conditioner = await GetAsync(staff, "/admin/products?q=conditioner");
        Tile(conditioner, "in-use").Count.ShouldBe(1);
        Tile(conditioner, "low").ShouldBe((0, "Low stock, 0 products"));
        Tile(conditioner, "not-in-use").Count.ShouldBe(0, "the tile stays while the salon has products no longer used, so the row does not jump");
    }

    [Fact]
    public async Task Each_voucher_tile_counts_the_vouchers_it_would_list_under_the_search()
    {
        using var desk = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Receptionist);

        var all = await GetAsync(desk, "/admin/payments/vouchers");
        Tile(all, "active").ShouldBe((2, "Can be used, 2 vouchers"));
        Tile(all, "all").ShouldBe((3, "All, 3 vouchers"));

        // A typed code finds a voucher whatever became of it (ADR 0057), so both tiles list the same one.
        var found = await GetAsync(desk, $"/admin/payments/vouchers?q={_refundedCode}");
        Tile(found, "active").ShouldBe((1, "Can be used, 1 voucher"));
        Tile(found, "all").ShouldBe((1, "All, 1 voucher"));

        var nothing = await GetAsync(desk, "/admin/payments/vouchers?show=all&q=1111");
        Tile(nothing, "active").Count.ShouldBe(0);
        Tile(nothing, "all").Count.ShouldBe(0);
    }

    [Fact]
    public async Task A_polish_salon_counts_its_own_rows_in_polish()
    {
        using var owner = await factory.SignedInClientAsync(HostB, _polish.Id, Role.Owner);

        Tile(await GetAsync(owner, "/admin/services"), "all").ShouldBe((5, "Wszystkie, usługi: 5"));
        Tile(await GetAsync(owner, "/admin/services?q=manicure"), "all").ShouldBe((1, "Wszystkie, 1 usługa"));
        Tile(await GetAsync(owner, "/admin/products"), "in-use").ShouldBe((3, "Wszystkie, produkty: 3"));
        Tile(await GetAsync(owner, "/admin/products"), "low").ShouldBe((3, "Niski stan, produkty: 3"));
        Tile(await GetAsync(owner, "/admin/payments/vouchers"), "all").ShouldBe((4, "Wszystkie, bony: 4"));
        Tile(await GetAsync(owner, $"/admin/payments/vouchers?q={_refundedCode}"), "all").ShouldBe((0, "Wszystkie, bony: 0"), "another salon's code is not here");
    }

    private static Service Service(string name, Guid? categoryId, int sortOrder, bool active = true)
        => new() { Name = name, Currency = "GBP", Duration = Duration.FromMinutes(30), Price = 20m, SortOrder = sortOrder, CategoryId = categoryId, IsActive = active };

    private static Product Product(string name, int onHand, bool active)
        => new() { Name = name, Currency = "GBP", RetailPrice = 10m, StockOnHand = onHand, LowStockAt = 3, IsActive = active };

    private Task<VoucherSummary> SellAsync(Guid tenantId, decimal amount)
        => InScopeAsync<IGiftVoucherService, VoucherSummary>(tenantId, s => s.SellAsync(amount, PaymentMethod.CardAtSalonTerminal, null, null, null));

    private async Task<T> InScopeAsync<TService, T>(Guid tenantId, Func<TService, Task<T>> act)
        where TService : notnull
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        return await act(scope.ServiceProvider.GetRequiredService<TService>());
    }

    private async Task InScopeAsync<TService>(Guid tenantId, Func<TService, Task> act)
        where TService : notnull
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        await act(scope.ServiceProvider.GetRequiredService<TService>());
    }

    private static async Task<string> GetAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(new Uri(path, UriKind.Relative));
        response.StatusCode.ShouldBe(HttpStatusCode.OK, path);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    /// <summary>A tile's count and its accessible name, read from the shared partial's markup (ADR 0114).</summary>
    private static (int Count, string Name) Tile(string html, string key)
    {
        var match = Regex.Match(html, $"<a aria-label=\"(?<name>[^\"]+)\"[^>]*data-testid=\"filter-tile\" data-key=\"{Regex.Escape(key)}\">[^<]+<span class=\"tile-count\" data-count=\"(?<count>\\d+)\" aria-hidden=\"true\"></span></a>");
        match.Success.ShouldBeTrue($"no filter tile {key} with a count");
        return (int.Parse(match.Groups["count"].Value, CultureInfo.InvariantCulture), match.Groups["name"].Value);
    }
}