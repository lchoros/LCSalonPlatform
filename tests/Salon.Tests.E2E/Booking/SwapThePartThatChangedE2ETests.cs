using Deque.AxeCore.Playwright;
using Microsoft.Playwright;
using Salon.Tests.E2E.Infrastructure;

namespace Salon.Tests.E2E.Booking;

/// <summary>
/// Swapping the part that changed (ADR 0103), on a phone: a category tile, a search and a page link on <c>/book</c>
/// change the list without loading the document again (a mark left on <c>window</c> survives each tap), the address
/// says where the client is, and the back and forward buttons walk the same steps a page load would have made.
/// </summary>
public class SwapThePartThatChangedE2ETests(KestrelAppFixture app) : IClassFixture<KestrelAppFixture>
{
    private const string Slug = "swap-studio";

    [Fact]
    public async Task A_category_tile_a_search_and_a_page_change_the_list_in_place_and_back_still_works()
    {
        var tenantId = await app.EnsureTenantAsync(Slug, "Swap Studio", [("Cut & blow-dry", 45, 45m)]);
        await app.EnsureDemoStaffAsync(tenantId);
        await app.UseDefaultSettingsAsync(tenantId);
        var services = new List<(string Category, string Name, string? VariantGroup, string? VariantLabel, int Minutes, decimal Price)>();
        for (var i = 1; i <= 11; i++)
        {
            services.Add(("Hair", $"Hair treatment {i:00}", null, null, 30, 10m + i));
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
            var response = await page.GotoAsync($"{app.TenantUrl(Slug)}/book");
            response.ShouldNotBeNull().Ok.ShouldBeTrue();
            (await page.GetByTestId("book-service").CountAsync()).ShouldBe(12);
            await page.EvaluateAsync("() => { window.sameDocument = true; }");

            // 1. A category tile: only the list changes; the document, and the tile under the finger, stay.
            await page.GetByTestId("filter-tile").Filter(new LocatorFilterOptions { HasText = "Brows" }).ClickAsync();
            await page.ReachAsync("**/book?category=*");
            (await page.GetByTestId("book-service").CountAsync()).ShouldBe(3);
            (await SameDocumentAsync(page)).ShouldBeTrue("the tile swapped the list instead of loading the page");
            (await page.GetByTestId("filter-tile").Filter(new LocatorFilterOptions { HasText = "Brows" }).GetAttributeAsync("aria-current")).ShouldBe("true");
            (await page.EvaluateAsync<string?>("() => document.activeElement?.dataset.testid")).ShouldBe("filter-tile", "the focus stays on the tiles");
            (await page.Locator("[data-swap-status]").TextContentAsync()).ShouldNotBeNull().ShouldStartWith("Updated.");
            await page.ScreenshotAsync(new PageScreenshotOptions
            {
                Path = Path.Combine(KestrelAppFixture.ScreenshotDirectory, "book-category-swapped-mobile-390.png"),
                FullPage = true,
            });
            var axe = await page.RunAxe();
            axe.Violations.ShouldBeEmpty(string.Join("; ", axe.Violations.Select(v => $"{v.Id}: {v.Help}")));

            // 2. Back: the address and the list return to all services, still without a page load; forward again.
            await page.GoBackAsync();
            await page.ReachAsync("**/book");
            (await page.GetByTestId("book-service").CountAsync()).ShouldBe(12);
            (await page.GetByTestId("filter-tile").Filter(new LocatorFilterOptions { HasText = "All" }).GetAttributeAsync("aria-current")).ShouldBe("true");
            await page.GoForwardAsync();
            await page.ReachAsync("**/book?category=*");
            (await page.GetByTestId("book-service").CountAsync()).ShouldBe(3);
            (await SameDocumentAsync(page)).ShouldBeTrue();

            // 3. A search keeps the category and swaps the list.
            await page.GetByTestId("search-input").FillAsync("brows 2");
            await page.GetByTestId("search-submit").ClickAsync();
            await page.ReachAsync("**/book?category=*&q=*");
            (await page.GetByTestId("book-service").CountAsync()).ShouldBe(1);
            (await page.GetByTestId("book-service").TextContentAsync()).ShouldNotBeNull().ShouldContain("Brows treatment 2");

            // 4. All services, then the second page: in place, and brought into sight.
            await page.GetByTestId("search-clear").ClickAsync();
            await page.ReachAsync(url => url.Contains("category=", StringComparison.Ordinal) && !url.Contains("q=", StringComparison.Ordinal));
            (await page.GetByTestId("book-service").CountAsync()).ShouldBe(3);
            await page.GetByTestId("filter-tile").Filter(new LocatorFilterOptions { HasText = "All" }).ClickAsync();
            await page.ReachAsync("**/book");
            await page.GetByTestId("pager-next").ClickAsync();
            await page.ReachAsync("**/book?page=2");
            (await page.GetByTestId("pager-status").TextContentAsync()).ShouldBe("Page 2 of 2");
            (await page.GetByTestId("book-service").CountAsync()).ShouldBe(2);
            (await SameDocumentAsync(page)).ShouldBeTrue();

            // 5. The address is a real one: opened on its own it shows the same page.
            await page.ReloadAsync();
            await page.ReachAsync("**/book?page=2");
            (await page.GetByTestId("pager-status").TextContentAsync()).ShouldBe("Page 2 of 2");
            (await SameDocumentAsync(page)).ShouldBeFalse("a reload is a new document; the mark proves the check can fail");

            // 6. A service still leads on as a plain link: to its staff step, or its time page where one person does it (ADR 0104).
            await page.GetByTestId("book-service").First.ClickAsync();
            await page.ReachAsync("**/book/**");
            await page.GoBackAsync();
            await page.ReachAsync("**/book?page=2");
            (await page.GetByTestId("pager-status").TextContentAsync()).ShouldBe("Page 2 of 2");
        }
        finally
        {
            await app.RemoveCategoriesAsync(tenantId);
        }
    }

    private static Task<bool> SameDocumentAsync(IPage page) => page.EvaluateAsync<bool>("() => window.sameDocument === true");
}