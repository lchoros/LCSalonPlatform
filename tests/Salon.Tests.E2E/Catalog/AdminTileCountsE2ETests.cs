using Deque.AxeCore.Playwright;
using Microsoft.Playwright;
using Salon.Core.Identity;
using Salon.Tests.E2E.Infrastructure;

namespace Salon.Tests.E2E.Catalog;

/// <summary>
/// Counts on the admin list's tiles (ADR 0126): the owner types into the services search on a phone, without Enter,
/// and every category tile says how many services it would list for what is typed, without a reload; a tile that would
/// list none stays in the row. 390 px, axe clean, no sideways scroll, captured for the PR.
/// </summary>
public class AdminTileCountsE2ETests(KestrelAppFixture app) : IClassFixture<KestrelAppFixture>
{
    // Own slug: test classes share one database and the fixture replaces the salon's rows.
    private const string Slug = "tile-counts-studio";
    private const string Email = "owner@tile-counts-studio.local";
    private const string Password = "Studio20!e2e";

    [Fact]
    public async Task The_owner_types_in_the_services_search_and_the_tile_counts_follow_without_a_reload()
    {
        var tenantId = await app.EnsureTenantAsync(Slug, "Tile Counts Studio", [("Cut & blow-dry", 45, 45m)]);
        await app.EnsureUserAsync(tenantId, Email, "Tile Counts Owner", Role.Owner, Password);
        await app.SetCatalogueAsync(tenantId,
        [
            ("Hair", "Ladies cut", null, null, 45, 40m),
            ("Hair", "Gents cut", null, null, 30, 25m),
            ("Hair", "Colour", null, null, 90, 80m),
            ("Nails", "Manicure", null, null, 45, 28m),
            ("Nails", "Gel manicure", null, null, 60, 35m),
        ]);
        try
        {
            await using var context = await app.Browser.NewContextAsync(new BrowserNewContextOptions
            {
                ViewportSize = new ViewportSize { Width = 390, Height = 844 },
            });
            var page = await context.NewPageAsync();
            await page.GotoAsync(app.TenantUrl(Slug) + "/admin/services");
            await page.GetByLabel("Email").FillAsync(Email);
            await page.GetByLabel("Password").FillAsync(Password);
            await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Sign in" }).ClickAsync();
            await page.ReachAsync("**/admin/services");
            var styled = await page.EvaluateAsync<bool>("() => Array.from(document.styleSheets).some(s => s.href && s.cssRules.length > 0)");
            await Assertions.Expect(Tile(page, "All, 5 services")).ToHaveCountAsync(1);
            await Assertions.Expect(Tile(page, "Hair, 3 services")).ToHaveCountAsync(1);
            await Assertions.Expect(Tile(page, "Nails, 2 services")).ToHaveCountAsync(1);
            await page.EvaluateAsync("() => { window.sameDocument = true; }");

            // Typing, no Enter: the list narrows in place and every tile counts what it would list for that search.
            var search = page.GetByRole(AriaRole.Searchbox, new PageGetByRoleOptions { Name = "Search services", Exact = true });
            await search.ClickAsync();
            await search.PressSequentiallyAsync("cut", new LocatorPressSequentiallyOptions { Delay = 40 });
            await page.ReachAsync("**/admin/services?q=cut");
            await Assertions.Expect(page.GetByTestId("service-card")).ToHaveCountAsync(2);
            await Assertions.Expect(Tile(page, "All, 2 services")).ToHaveCountAsync(1);
            await Assertions.Expect(Tile(page, "Hair, 2 services")).ToHaveCountAsync(1);
            await Assertions.Expect(Tile(page, "Nails, 0 services")).ToHaveCountAsync(1);
            (await page.GetByTestId("filter-tile").CountAsync()).ShouldBe(3, "a tile that would list nothing stays in the row");
            (await page.EvaluateAsync<bool>("() => window.sameDocument === true")).ShouldBeTrue("typing swapped the list instead of loading the page");
            (await page.EvaluateAsync<string>("() => document.activeElement?.getAttribute('type') ?? ''")).ShouldBe("search", "the field keeps the focus");

            // A word more: the counts follow again.
            await search.PressSequentiallyAsync(" gents", new LocatorPressSequentiallyOptions { Delay = 40 });
            await page.ReachAsync("**/admin/services?q=cut+gents");
            await Assertions.Expect(Tile(page, "All, 1 service")).ToHaveCountAsync(1);
            await Assertions.Expect(Tile(page, "Hair, 1 service")).ToHaveCountAsync(1);
            await Assertions.Expect(Tile(page, "Nails, 0 services")).ToHaveCountAsync(1);
            (await page.EvaluateAsync<bool>("() => window.sameDocument === true")).ShouldBeTrue();
            if (styled)
            {
                (await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth")).ShouldBeLessThanOrEqualTo(390);
            }

            await page.WaitForFunctionAsync("() => !document.getAnimations().some(a => a.playState === 'running')");
            await page.ScreenshotAsync(new PageScreenshotOptions
            {
                Path = Path.Combine(KestrelAppFixture.ScreenshotDirectory, "admin-services-tile-counts-mobile-390.png"),
                FullPage = true,
            });
            var axe = await page.RunAxe();
            axe.Violations.ShouldBeEmpty(string.Join("; ", axe.Violations.Select(v => $"{v.Id}: {v.Help}")));
        }
        finally
        {
            await app.RemoveCategoriesAsync(tenantId);
        }
    }

    private static ILocator Tile(IPage page, string name)
        => page.GetByRole(AriaRole.Link, new PageGetByRoleOptions { Name = name, Exact = true });
}