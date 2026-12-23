using Microsoft.Playwright;
using Salon.Core.Catalog;
using Salon.Tests.E2E.Infrastructure;

namespace Salon.Tests.E2E.Booking;

/// <summary>
/// The page stays where it is when the list grows (the owner, 2026-12-23: "entire screen is moving"). In a tall window
/// a short list fits without a scrollbar; opening a service's options or picking a longer category brings the scrollbar
/// in, and without room kept for it everything centred slid sideways under the pointer. Walked in a Chromium that draws
/// its scrollbars, which the usual headless one hides.
/// </summary>
public class PageKeepsItsPlaceE2ETests(KestrelAppFixture app) : IClassFixture<KestrelAppFixture>
{
    private const string Slug = "studio-20";
    private const int Width = 1280;

    /// <summary>A service with ten options first, as the pilot salon's colour services have, a long category and a short one.</summary>
    private static readonly List<(string Category, string Name, string? VariantGroup, string? VariantLabel, int Minutes, decimal Price)> Catalogue =
    [
        .. Enumerable.Range(1, 10).Select(i => ("Hair", "Foils highlights" + ServiceRules.VariantSeparator + $"Option {i}", (string?)"Foils highlights", (string?)$"Option {i}", 60 + (i * 10), 60m + (i * 5))),
        ("Hair", "Blow-dry", null, null, 30, 20m),
        ("Hair", "Toner", null, null, 60, 38m),
        .. Enumerable.Range(1, 8).Select(i => ("Hair", $"Cut {i}", (string?)null, (string?)null, 30, 20m + i)),
        ("Waxing", "Underarm wax", null, null, 15, 10m),
    ];

    [Fact]
    public async Task Opening_a_service_s_options_in_a_tall_window_does_not_move_the_page()
    {
        var tenantId = await app.EnsureTenantAsync(Slug, "Studio 20", [("Cut & blow-dry", 45, 45m)]);
        await app.SetCatalogueAsync(tenantId, Catalogue);
        try
        {
            await using var context = await NewContextAsync();
            var page = await OpenListAsync(context);
            if (!await StylesheetLoadedAsync(page))
            {
                return; // CI builds no Tailwind output yet: an unstyled page has no centred layout to move.
            }

            await FitWindowToPageAsync(page);
            var before = await PlaceAsync(page);

            await page.GetByTestId("variant-group").First.Locator("summary").ClickAsync();
            await page.GetByText("Option 10").WaitForAsync();

            await ShouldHaveStayedAsync(page, before);
        }
        finally
        {
            await app.RemoveCategoriesAsync(tenantId);
        }
    }

    [Fact]
    public async Task Picking_a_longer_category_in_a_tall_window_does_not_move_the_page()
    {
        var tenantId = await app.EnsureTenantAsync(Slug, "Studio 20", [("Cut & blow-dry", 45, 45m)]);
        await app.SetCatalogueAsync(tenantId, Catalogue);
        try
        {
            await using var context = await NewContextAsync();
            var page = await OpenListAsync(context);
            if (!await StylesheetLoadedAsync(page))
            {
                return; // CI builds no Tailwind output yet: an unstyled page has no centred layout to move.
            }

            await Tile(page, "Waxing").ClickAsync();
            await page.GetByTestId("variant-group").WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Detached });
            await FitWindowToPageAsync(page);
            var before = await PlaceAsync(page);

            await Tile(page, "Hair").ClickAsync();
            await page.GetByTestId("variant-group").First.WaitForAsync();

            await ShouldHaveStayedAsync(page, before);
        }
        finally
        {
            await app.RemoveCategoriesAsync(tenantId);
        }
    }

    private async Task<IBrowserContext> NewContextAsync()
        => await (await app.BrowserWithScrollbarsAsync()).NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = Width, Height = 800 } });

    private async Task<IPage> OpenListAsync(IBrowserContext context)
    {
        var page = await context.NewPageAsync();
        await page.GotoAsync(app.TenantUrl(Slug) + "/book");
        await page.GetByTestId("service-filters").WaitForAsync();
        return page;
    }

    /// <summary>Makes the window a little taller than the page, so the page fits with no scrollbar, like a tall screen.</summary>
    private static async Task FitWindowToPageAsync(IPage page)
    {
        var height = await page.EvaluateAsync<int>("() => document.documentElement.scrollHeight");
        await page.SetViewportSizeAsync(Width, height + 40);
        (await page.EvaluateAsync<bool>("() => document.documentElement.scrollHeight <= window.innerHeight")).ShouldBeTrue("the short list should fit the window");
    }

    private static Task<double> PlaceAsync(IPage page)
        => page.EvaluateAsync<double>("() => document.querySelector('h1').getBoundingClientRect().left");

    private static async Task ShouldHaveStayedAsync(IPage page, double before)
    {
        (await page.EvaluateAsync<bool>("() => document.documentElement.scrollHeight > window.innerHeight")).ShouldBeTrue("the longer list should need the scrollbar");
        (await PlaceAsync(page)).ShouldBe(before, "the heading moved sideways when the scrollbar came in");
    }

    private static ILocator Tile(IPage page, string category)
        => page.GetByTestId("service-filters").Locator("a", new LocatorLocatorOptions { HasTextString = category });

    /// <summary>True when a stylesheet resolved with rules in it (a 404 or an empty body parses to zero rules).</summary>
    private static Task<bool> StylesheetLoadedAsync(IPage page)
        => page.EvaluateAsync<bool>("() => Array.from(document.styleSheets).some(s => s.href && s.cssRules.length > 0)");
}