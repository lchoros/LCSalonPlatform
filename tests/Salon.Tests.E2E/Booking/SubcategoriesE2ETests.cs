using Deque.AxeCore.Playwright;
using Microsoft.Playwright;
using Salon.Tests.E2E.Infrastructure;

namespace Salon.Tests.E2E.Booking;

/// <summary>
/// A client on a phone narrows a category to one of its subcategories (ADR 0101): the first row of tiles stays the
/// top-level categories, a tap on Hair opens a second, smaller row of pills ("All Hair", Women, Men), a pill narrows
/// the list and "All Hair" widens it again. 390 px, axe clean, no horizontal scroll, pills a full touch target.
/// </summary>
public class SubcategoriesE2ETests(KestrelAppFixture app) : IClassFixture<KestrelAppFixture>
{
    private const string Slug = "studio-20";

    [Fact]
    public async Task A_client_narrows_hair_to_women_with_the_second_row_on_a_phone()
    {
        var tenantId = await app.EnsureTenantAsync(Slug, "Studio 20", [("Cut & blow-dry", 45, 45m)]);
        await app.EnsureDemoStaffAsync(tenantId);
        await app.UseDefaultSettingsAsync(tenantId);
        var services = new List<(string Category, string Name, string? VariantGroup, string? VariantLabel, int Minutes, decimal Price)>
        {
            ("Hair", "Consultation", null, null, 15, 10m),
        };
        for (var i = 1; i <= 6; i++)
        {
            services.Add(("Hair > Women", $"Ladies treatment {i}", null, null, 30, 20m + i));
        }

        for (var i = 1; i <= 3; i++)
        {
            services.Add(("Hair > Men", $"Gents treatment {i}", null, null, 30, 15m + i));
        }

        for (var i = 1; i <= 3; i++)
        {
            services.Add(("Brows", $"Brows treatment {i}", null, null, 15, 10m + i));
        }

        await app.SetCatalogueAsync(tenantId, services);
        try
        {
            await using var context = await app.Browser.NewContextAsync(new BrowserNewContextOptions
            {
                ViewportSize = new ViewportSize { Width = 390, Height = 844 },
            });
            var page = await context.NewPageAsync();

            // 1. One row of top-level categories; no second row before a category is chosen.
            var response = await page.GotoAsync($"{app.TenantUrl(Slug)}/book");
            response.ShouldNotBeNull().Ok.ShouldBeTrue();
            var styled = await StylesheetLoadedAsync(page);
            (await page.GetByTestId("filter-tile").CountAsync()).ShouldBe(3, "All, Hair and Brows");
            (await page.GetByTestId("subfilter-tiles").CountAsync()).ShouldBe(0);

            // 2. Hair opens its subcategories as a second row and lists all of Hair.
            await page.GetByTestId("filter-tile").Filter(new LocatorFilterOptions { HasText = "Hair" }).ClickAsync();
            await page.ReachAsync("**/book?category=*");
            (await page.GetByTestId("subfilter-tile").AllTextContentsAsync()).ShouldBe(["All Hair", "Women", "Men"]);
            (await page.GetByTestId("subfilter-tile").First.GetAttributeAsync("aria-current")).ShouldBe("true");
            (await page.GetByTestId("book-service").CountAsync()).ShouldBe(10);
            await CheckPageAsync(page, styled, "subfilter-tile", "book-subcategories-mobile-390.png");

            // On a computer both rows are slim (the owner found them heavy); 44 px is for a finger.
            if (styled)
            {
                await page.SetViewportSizeAsync(1100, 844);
                (await page.GetByTestId("filter-tile").First.BoundingBoxAsync()).ShouldNotBeNull().Height.ShouldBeInRange(32, 38);
                (await page.GetByTestId("subfilter-tile").First.BoundingBoxAsync()).ShouldNotBeNull().Height.ShouldBeInRange(28, 34);
                await page.ScreenshotAsync(new PageScreenshotOptions { Path = Path.Combine(KestrelAppFixture.ScreenshotDirectory, "book-subcategories-desktop-1100.png") });
                await page.SetViewportSizeAsync(390, 844);
            }

            // 3. Women narrows the list; Hair stays chosen in the first row.
            var hairUrl = page.Url;
            await page.GetByTestId("subfilter-tile").Filter(new LocatorFilterOptions { HasText = "Women" }).ClickAsync();
            await page.ReachAsync(url => url != hairUrl && url.Contains("/book?category=", StringComparison.Ordinal));
            (await page.GetByTestId("book-service").CountAsync()).ShouldBe(6);
            (await page.GetByTestId("subfilter-tile").Filter(new LocatorFilterOptions { HasText = "Women" }).GetAttributeAsync("aria-current")).ShouldBe("true");
            (await page.GetByTestId("filter-tile").Filter(new LocatorFilterOptions { HasText = "Hair" }).GetAttributeAsync("aria-current")).ShouldBe("true");
            await CheckPageAsync(page, styled, "subfilter-tile", "book-subcategory-chosen-mobile-390.png");

            // 4. "All Hair" widens it again.
            await page.GetByTestId("subfilter-tile").Filter(new LocatorFilterOptions { HasText = "All Hair" }).ClickAsync();
            await page.ReachAsync(url => url == hairUrl);
            (await page.GetByTestId("book-service").CountAsync()).ShouldBe(10);
        }
        finally
        {
            await app.RemoveCategoriesAsync(tenantId);
        }
    }

    /// <summary>Touch target (when styled), no sideways scroll, a screenshot for the PR and an axe pass.</summary>
    private static async Task CheckPageAsync(IPage page, bool styled, string targetTestId, string screenshot)
    {
        if (styled)
        {
            (await page.GetByTestId(targetTestId).First.BoundingBoxAsync()).ShouldNotBeNull().Height.ShouldBeGreaterThanOrEqualTo(44);
            (await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth")).ShouldBeLessThanOrEqualTo(390);
        }

        await page.ScreenshotAsync(new PageScreenshotOptions
        {
            Path = Path.Combine(KestrelAppFixture.ScreenshotDirectory, screenshot),
            FullPage = true,
        });
        var axe = await page.RunAxe();
        axe.Violations.ShouldBeEmpty(string.Join("; ", axe.Violations.Select(v => $"{v.Id}: {v.Help}")));
    }

    /// <summary>True when a stylesheet resolved with rules in it (a 404 or an empty body parses to zero rules).</summary>
    private static Task<bool> StylesheetLoadedAsync(IPage page)
        => page.EvaluateAsync<bool>("() => Array.from(document.styleSheets).some(s => s.href && s.cssRules.length > 0)");
}