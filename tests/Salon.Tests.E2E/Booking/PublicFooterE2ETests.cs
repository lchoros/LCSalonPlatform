using Deque.AxeCore.Playwright;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Salon.Services.Locations;
using Salon.Tests.E2E.Infrastructure;

namespace Salon.Tests.E2E.Booking;

/// <summary>
/// The salon's footer (ADR 0141) on a phone and on a wide screen: the salon's pages, My bookings and the privacy notice
/// in three short columns, then the salon's name and address. Its links work, it is axe clean and nothing scrolls
/// sideways.
/// </summary>
public class PublicFooterE2ETests(KestrelAppFixture app) : IClassFixture<KestrelAppFixture>
{
    private const string Slug = "studio-20";

    private static readonly (string Name, int Minutes, decimal Price)[] Services =
    [
        ("Cut & blow-dry", 45, 45m),
        ("Beard trim", 20, 15m),
    ];

    [Theory]
    [InlineData(390, 844, "public-footer-mobile-390.png")]
    [InlineData(1280, 800, "public-footer-desktop-1280.png")]
    public async Task The_service_list_ends_with_the_salon_s_pages_name_and_address(int width, int height, string screenshot)
    {
        var tenantId = await app.EnsureTenantAsync(Slug, "Studio 20", Services);
        await app.InTenantAsync(tenantId, services =>
            services.GetRequiredService<ILocationService>().SaveMainAsync(new LocationDetails(null, "20 Drake Street", null, "Rochdale", "OL16 1NT", "01632 960020", "hello@studio20.example")));
        await using var context = await app.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = width, Height = height } });
        var page = await context.NewPageAsync();

        await page.GotoAsync(app.TenantUrl(Slug) + "/book");
        await page.ReachAsync("**/book");

        var footer = page.GetByTestId("public-footer");
        await footer.ScrollIntoViewIfNeededAsync();
        (await footer.GetByTestId("footer-salon-name").TextContentAsync()).ShouldBe("Studio 20");
        (await footer.GetByTestId("footer-address").TextContentAsync()).ShouldBe("20 Drake Street, Rochdale OL16 1NT");
        (await footer.GetByRole(AriaRole.Link).AllTextContentsAsync()).ShouldBe(["Services", "About us", "Staff", "My bookings", "How we use your details"]);

        await SettleAsync(page);
        if (await StylesheetLoadedAsync(page))
        {
            (await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth")).ShouldBeLessThanOrEqualTo(width);
            // Three columns side by side, as on Versum: the first link of each starts on the same line.
            var services = (await footer.GetByTestId("footer-services").BoundingBoxAsync()).ShouldNotBeNull();
            var privacy = (await footer.GetByTestId("footer-privacy").BoundingBoxAsync()).ShouldNotBeNull();
            privacy.Y.ShouldBe(services.Y, 1);
            privacy.X.ShouldBeGreaterThan(services.X);
        }

        await page.ScreenshotAsync(new PageScreenshotOptions { Path = Path.Combine(KestrelAppFixture.ScreenshotDirectory, screenshot), FullPage = true });
        var axe = await page.RunAxe();
        axe.Violations.ShouldBeEmpty(string.Join("; ", axe.Violations.Select(v => $"{v.Id}: {v.Help}")));

        await footer.GetByTestId("footer-about").ClickAsync();
        await page.ReachAsync("**/about");
        (await page.GetByTestId("about-title").TextContentAsync()).ShouldBe("Studio 20");
    }

    /// <summary>Nothing is still fading in: a picture or an axe pass taken mid-fade sees two pages at once (ADR 0092).</summary>
    private static async Task SettleAsync(IPage page)
        => await page.WaitForFunctionAsync("() => document.readyState === 'complete' && !document.getAnimations().some(a => a.playState === 'running')");

    /// <summary>True when a stylesheet resolved with rules in it (a 404 or an empty body parses to zero rules).</summary>
    private static Task<bool> StylesheetLoadedAsync(IPage page)
        => page.EvaluateAsync<bool>("() => Array.from(document.styleSheets).some(s => s.href && s.cssRules.length > 0)");
}