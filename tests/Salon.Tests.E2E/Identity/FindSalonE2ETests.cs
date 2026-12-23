using Deque.AxeCore.Playwright;
using Microsoft.Playwright;
using Salon.Tests.E2E.Infrastructure;

namespace Salon.Tests.E2E.Identity;

/// <summary>
/// "Sign in to your salon" on a phone (ADR 0138): the platform home leads there, the box sits with the rest of the
/// address beside it, an unknown address is answered on the page, and the page passes axe.
/// </summary>
public class FindSalonE2ETests(KestrelAppFixture app) : IClassFixture<KestrelAppFixture>
{
    [Fact]
    public async Task Staff_reach_the_salon_box_from_the_home_page_on_a_phone()
    {
        await using var context = await app.Browser.NewContextAsync(new BrowserNewContextOptions
        {
            ViewportSize = new ViewportSize { Width = 390, Height = 844 },
        });
        var page = await context.NewPageAsync();

        await page.GotoAsync(app.BaseUrl + "/");
        await page.GetByTestId("find-salon-link").ClickAsync();
        await page.GetByTestId("find-salon-form").WaitForAsync();

        await page.Locator("#salon").FillAsync("nobody-here");
        await page.GetByTestId("find-salon-form").Locator("button[type=submit]").ClickAsync();
        await page.GetByTestId("find-salon-not-found").WaitForAsync();
        (await page.Locator("#salon").InputValueAsync()).ShouldBe("nobody-here");

        await page.ScreenshotAsync(new PageScreenshotOptions
        {
            Path = Path.Combine(KestrelAppFixture.ScreenshotDirectory, "find-salon-mobile-390.png"),
            FullPage = true,
        });
        var axe = await page.RunAxe();
        axe.Violations.ShouldBeEmpty(string.Join("; ", axe.Violations.Select(v => $"{v.Id}: {v.Help}")));
    }
}