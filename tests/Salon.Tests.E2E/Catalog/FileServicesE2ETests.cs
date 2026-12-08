using Deque.AxeCore.Playwright;
using Microsoft.Playwright;
using Salon.Core.Identity;
using Salon.Tests.E2E.Infrastructure;

namespace Salon.Tests.E2E.Catalog;

/// <summary>
/// The owner files a flat Hair category under its subcategories on a phone (ADR 0110): from the categories page to
/// "File services under subcategories", the pickers come pre-set where a name says Kids, Men or Women, one Save files
/// them, and on <c>/book</c> the Kids pill now lists the Kids services. 390 px, axe clean, no sideways scroll.
/// </summary>
public class FileServicesE2ETests(KestrelAppFixture app) : IClassFixture<KestrelAppFixture>
{
    private const string Slug = "studio-20";
    private const string Email = "file-owner@studio20.example";
    private const string Password = "File-services-2026!";

    [Fact]
    public async Task The_owner_files_hair_under_kids_men_and_women_and_the_booking_page_follows()
    {
        var tenantId = await app.EnsureTenantAsync(Slug, "Studio 20", [("Cut & blow-dry", 45, 45m)]);
        await app.EnsureDemoStaffAsync(tenantId);
        await app.UseDefaultSettingsAsync(tenantId);
        await app.SetCatalogueAsync(tenantId,
        [
            ("Hair", "HAIR KIDS 21: Boy's Haircut", null, null, 30, 15m),
            ("Hair", "HAIR KIDS 22: Girl's Haircut", null, null, 30, 18m),
            ("Hair", "HAIR MEN 17: Haircut Scissors", null, null, 30, 25m),
            ("Hair", "HAIR MEN 18: Skin Fade", null, null, 45, 28m),
            ("Hair", "HAIR WOMEN 01: Full Colour", null, null, 120, 85m),
            ("Hair", "HAIR WOMEN 02: Root Colour", null, null, 90, 65m),
            ("Hair", "Consultation", null, null, 15, 0m),
            ("Hair > Kids", "Kids fringe trim", null, null, 15, 8m),
            ("Hair > Men", "Beard trim", null, null, 15, 12m),
            ("Hair > Women", "Blow-dry", null, null, 45, 35m),
        ]);
        await app.EnsureUserAsync(tenantId, Email, "Studio 20 Owner", Role.Owner, Password);
        try
        {
            await using var context = await app.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = 390, Height = 844 } });
            var page = await context.NewPageAsync();

            // 1. Before: the Kids pill on /book holds the one service filed there.
            Assert200(await page.GotoAsync($"{app.TenantUrl(Slug)}/book"));
            (await KidsServicesOnBookAsync(page)).ShouldBe(1);

            // 2. From the categories page to the filing page of Hair.
            await SignInAsync(page, "/admin/services/categories");
            await page.GetByRole(AriaRole.Link, new PageGetByRoleOptions { Name = "File services under subcategories" }).ClickAsync();
            await page.ReachAsync("**/admin/services/categories/*/file");
            await SettledAsync(page);

            (await ChosenAsync(page, "HAIR KIDS 21: Boy's Haircut")).ShouldBe("Kids");
            (await ChosenAsync(page, "HAIR MEN 17: Haircut Scissors")).ShouldBe("Men");
            (await ChosenAsync(page, "HAIR WOMEN 01: Full Colour")).ShouldBe("Women", "Men is not found inside Women");
            (await ChosenAsync(page, "Consultation")).ShouldBe("Hair");
            (await ChosenAsync(page, "Blow-dry")).ShouldBe("Women");
            (await page.GetByTestId("badge-suggested").CountAsync()).ShouldBe(6);
            if (await StylesheetLoadedAsync(page))
            {
                (await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth")).ShouldBeLessThanOrEqualTo(390);
                (await page.GetByRole(AriaRole.Combobox, new PageGetByRoleOptions { Name = "Consultation", Exact = true }).BoundingBoxAsync()).ShouldNotBeNull().Height.ShouldBeGreaterThanOrEqualTo(44);
            }

            await page.ScreenshotAsync(new PageScreenshotOptions { Path = Path.Combine(KestrelAppFixture.ScreenshotDirectory, "admin-file-services-mobile-390.png"), FullPage = true });
            var axe = await page.RunAxe();
            axe.Violations.ShouldBeEmpty(string.Join("; ", axe.Violations.Select(v => $"{v.Id}: {v.Help}")));

            // 3. One Save files the six, back on the categories page with a count.
            await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Save" }).ClickAsync();
            await page.ReachAsync("**/admin/services/categories");
            (await page.GetByTestId("flash").TextContentAsync()).ShouldNotBeNull().Trim().ShouldBe("6 services filed.");

            // 4. The booking page follows: the Kids pill now lists the three Kids services.
            Assert200(await page.GotoAsync($"{app.TenantUrl(Slug)}/book"));
            (await KidsServicesOnBookAsync(page)).ShouldBe(3);
        }
        finally
        {
            await app.RemoveCategoriesAsync(tenantId);
        }
    }

    /// <summary>From the top of <c>/book</c>: Hair in the first row, then Kids in the second; how many services it lists.</summary>
    private static async Task<int> KidsServicesOnBookAsync(IPage page)
    {
        await page.GetByTestId("filter-tile").Filter(new LocatorFilterOptions { HasText = "Hair" }).ClickAsync();
        await page.ReachAsync("**/book?category=*");
        var hairUrl = page.Url;
        (await page.GetByTestId("subfilter-tile").AllTextContentsAsync()).Select(t => t.Trim()).ShouldBe(["All Hair", "Kids", "Men", "Women"]);
        await page.GetByTestId("subfilter-tile").Filter(new LocatorFilterOptions { HasText = "Kids" }).ClickAsync();
        await page.ReachAsync(url => url != hairUrl && url.Contains("/book?category=", StringComparison.Ordinal));
        return await page.GetByTestId("book-service").CountAsync();
    }

    /// <summary>The text of the option the picker named after <paramref name="service"/> has chosen.</summary>
    private static Task<string> ChosenAsync(IPage page, string service)
        => page.GetByRole(AriaRole.Combobox, new PageGetByRoleOptions { Name = service, Exact = true })
            .EvaluateAsync<string>("select => select.options[select.selectedIndex].text.trim()");

    /// <summary>The page has loaded and nothing on it is still fading in, so a picture or an axe pass sees it as it stays.</summary>
    private static async Task SettledAsync(IPage page)
        => await page.WaitForFunctionAsync("() => document.readyState === 'complete' && !document.getAnimations().some(a => a.playState === 'running')");

    private static Task<bool> StylesheetLoadedAsync(IPage page)
        => page.EvaluateAsync<bool>("() => Array.from(document.styleSheets).some(s => s.href && s.cssRules.length > 0)");

    private static void Assert200(IResponse? response) => response.ShouldNotBeNull().Ok.ShouldBeTrue();

    private async Task SignInAsync(IPage page, string path)
    {
        await page.GotoAsync(app.TenantUrl(Slug) + path);
        await page.GetByLabel("Email").FillAsync(Email);
        await page.GetByLabel("Password").FillAsync(Password);
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Sign in" }).ClickAsync();
        await page.ReachAsync("**" + path);
    }
}