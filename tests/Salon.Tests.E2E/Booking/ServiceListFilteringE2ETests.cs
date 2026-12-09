using Deque.AxeCore.Playwright;
using Microsoft.Playwright;
using Salon.Tests.E2E.Infrastructure;

namespace Salon.Tests.E2E.Booking;

/// <summary>
/// Filtering the service list on a phone (ADR 0114): a client types into the search without pressing Enter and the
/// list narrows in place, every tile says how many services it holds for that search (one with none stays, pale), the
/// field keeps the focus, the caret and what was typed while an answer was on its way, and "Clear" brings the whole
/// list back with the focus still in the field. Hair then shows its own services and each subcategory's under a
/// heading, on one page. 390 px, axe clean, no sideways scroll, tap targets of 44 px.
/// </summary>
public class ServiceListFilteringE2ETests(KestrelAppFixture app) : IClassFixture<KestrelAppFixture>
{
    private const string Slug = "filter-studio";

    [Fact]
    public async Task A_client_types_a_search_sees_the_list_and_the_counts_follow_and_clears_it_on_a_phone()
    {
        var tenantId = await app.EnsureTenantAsync(Slug, "Filter Studio", [("Cut & blow-dry", 45, 45m)]);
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
            var response = await page.GotoAsync($"{app.TenantUrl(Slug)}/book");
            response.ShouldNotBeNull().Ok.ShouldBeTrue();
            var styled = await page.EvaluateAsync<bool>("() => Array.from(document.styleSheets).some(s => s.href && s.cssRules.length > 0)");
            await page.EvaluateAsync("() => { window.sameDocument = true; }");
            var steps = await page.EvaluateAsync<int>("() => history.length");
            (await Tile(page, "All, 13 services").CountAsync()).ShouldBe(1);
            var search = page.GetByRole(AriaRole.Searchbox, new PageGetByRoleOptions { Name = "Search services" });

            // 1. Typing, no Enter: the list narrows in place, the counts follow, Brows stays with none, the field keeps
            //    the focus and the caret.
            await search.PressSequentiallyAsync("gents", new LocatorPressSequentiallyOptions { Delay = 40 });
            await page.ReachAsync("**/book?q=gents");
            (await page.GetByTestId("book-service").CountAsync()).ShouldBe(3);
            (await Tile(page, "All, 3 services").CountAsync()).ShouldBe(1);
            (await Tile(page, "Hair, 3 services").CountAsync()).ShouldBe(1);
            (await Tile(page, "Brows, 0 services").CountAsync()).ShouldBe(1, "a tile that holds nothing stays in the row");
            (await page.GetByTestId("filter-tile").CountAsync()).ShouldBe(3);
            (await FieldAsync(page)).ShouldBe(("list-search", "gents", 5));
            (await SameDocumentAsync(page)).ShouldBeTrue("typing swapped the list instead of loading the page");
            await page.WaitForFunctionAsync("() => document.querySelector('[data-swap-status]')?.textContent === 'Updated. 3 services'");
            await CheckPageAsync(page, styled, "book-search-typed-mobile-390.png");
            (await page.EvaluateAsync<int>("() => history.length")).ShouldBe(steps, "the address follows the search without a step per pause");

            // 2. An answer that arrives while the client is still typing does not take the field from them: it is held
            //    until a character more is typed, and the field keeps the focus, the caret and that character.
            var held = new TaskCompletionSource();
            var release = new TaskCompletionSource();
            var holding = true;
            await page.RouteAsync(url => url.Contains("q=gents", StringComparison.Ordinal), async route =>
            {
                if (holding)
                {
                    holding = false;
                    held.SetResult();
                    await release.Task;
                }

                await route.ContinueAsync();
            });
            await search.PressSequentiallyAsync(" ");
            await held.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await search.PressSequentiallyAsync("2");
            release.SetResult();
            await page.ReachAsync("**/book?q=gents+2");
            (await page.GetByTestId("book-service").CountAsync()).ShouldBe(1);
            (await page.GetByTestId("book-service").TextContentAsync()).ShouldNotBeNull().ShouldContain("Gents treatment 2");
            (await FieldAsync(page)).ShouldBe(("list-search", "gents 2", 7));
            await page.UnrouteAllAsync();

            // 3. "Clear" empties the field, leaves the focus in it and brings the whole list back.
            var clear = page.GetByRole(AriaRole.Link, new PageGetByRoleOptions { Name = "Clear", Exact = true });
            if (styled)
            {
                (await clear.BoundingBoxAsync()).ShouldNotBeNull().Height.ShouldBeGreaterThanOrEqualTo(44);
            }

            await clear.ClickAsync();
            await page.ReachAsync("**/book");
            (await page.GetByTestId("book-service").CountAsync()).ShouldBe(12);
            (await Tile(page, "All, 13 services").CountAsync()).ShouldBe(1);
            (await FieldAsync(page)).ShouldBe(("list-search", string.Empty, 0));
            (await SameDocumentAsync(page)).ShouldBeTrue();

            // 4. Hair: its own service first, then Women and Men under their headings, all ten on one page.
            await Tile(page, "Hair, 10 services").ClickAsync();
            await page.ReachAsync("**/book?category=*");
            (await page.GetByTestId("book-service").CountAsync()).ShouldBe(10);
            (await page.GetByTestId("pager").CountAsync()).ShouldBe(0);
            (await page.GetByTestId("service-subheading").AllTextContentsAsync()).ShouldBe(["Women", "Men"]);
            (await page.GetByRole(AriaRole.Heading, new PageGetByRoleOptions { Name = "Women", Level = 2 }).CountAsync()).ShouldBe(1);
            (await page.GetByRole(AriaRole.Link, new PageGetByRoleOptions { Name = "Women, 6 services" }).CountAsync()).ShouldBe(1);
            await CheckPageAsync(page, styled, "book-category-headings-mobile-390.png");
        }
        finally
        {
            await app.RemoveCategoriesAsync(tenantId);
        }
    }

    private static ILocator Tile(IPage page, string name)
        => page.GetByRole(AriaRole.Link, new PageGetByRoleOptions { Name = name, Exact = true });

    /// <summary>The focused element's id, the field's value and where its caret is.</summary>
    private static async Task<(string Id, string Value, int Caret)> FieldAsync(IPage page)
    {
        var field = await page.EvaluateAsync<string[]>("() => [document.activeElement?.id ?? '', document.getElementById('list-search').value, String(document.getElementById('list-search').selectionStart)]");
        return (field[0], field[1], int.Parse(field[2], System.Globalization.CultureInfo.InvariantCulture));
    }

    private static Task<bool> SameDocumentAsync(IPage page) => page.EvaluateAsync<bool>("() => window.sameDocument === true");

    /// <summary>Tile height and no sideways scroll (when styled), a screenshot for the PR and an axe pass.</summary>
    private static async Task CheckPageAsync(IPage page, bool styled, string screenshot)
    {
        if (styled)
        {
            (await page.GetByTestId("filter-tile").First.BoundingBoxAsync()).ShouldNotBeNull().Height.ShouldBeGreaterThanOrEqualTo(44);
            (await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth")).ShouldBeLessThanOrEqualTo(390);
        }

        await page.WaitForFunctionAsync("() => !document.getAnimations().some(a => a.playState === 'running')");
        await page.ScreenshotAsync(new PageScreenshotOptions
        {
            Path = Path.Combine(KestrelAppFixture.ScreenshotDirectory, screenshot),
            FullPage = true,
        });
        var axe = await page.RunAxe();
        axe.Violations.ShouldBeEmpty(string.Join("; ", axe.Violations.Select(v => $"{v.Id}: {v.Help}")));
    }
}