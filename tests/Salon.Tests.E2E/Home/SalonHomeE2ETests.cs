using Deque.AxeCore.Playwright;
using Microsoft.Playwright;
using Salon.Tests.E2E.Infrastructure;

namespace Salon.Tests.E2E.Home;

/// <summary>
/// The salon's own address on a phone (ADR 0139): it opens straight on the service list, where every service has its
/// price and a Book button, as clients know from Versum. The list is the booking page too (ADR 0094).
/// </summary>
public class SalonHomeE2ETests(KestrelAppFixture app) : IClassFixture<KestrelAppFixture>
{
    private const string Slug = "studio-20";
    private const int Width = 390;

    private static readonly (string Name, int Minutes, decimal Price)[] Services =
    [
        ("Cut & blow-dry", 45, 45m),
        ("Full head colour", 90, 85m),
    ];

    [Fact]
    public async Task The_salon_address_opens_on_the_service_list()
    {
        await app.EnsureTenantAsync(Slug, "Studio 20", Services);
        await using var context = await app.Browser.NewContextAsync(new BrowserNewContextOptions
        {
            ViewportSize = new ViewportSize { Width = Width, Height = 844 },
        });
        var page = await context.NewPageAsync();

        await page.GotoAsync(app.TenantUrl(Slug) + "/");
        await page.ReachAsync(url => new Uri(url).AbsolutePath == "/book");
        (await page.GetByRole(AriaRole.Heading, new() { Level = 1 }).TextContentAsync()).ShouldBe("Choose a service");
        var rows = page.GetByTestId("book-service");
        (await rows.CountAsync()).ShouldBe(Services.Length);
        (await page.GetByTestId("service-price").AllTextContentsAsync()).ShouldBe(["£45.00", "£85.00"]);

        // CI builds no Tailwind output, so layout (tap target, overflow) is only asserted when the stylesheet is present.
        var styled = await StylesheetLoadedAsync(page);
        if (styled)
        {
            (await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth")).ShouldBeLessThanOrEqualTo(Width);
        }

        await page.ScreenshotAsync(new PageScreenshotOptions
        {
            Path = Path.Combine(KestrelAppFixture.ScreenshotDirectory, $"salon-home-mobile-{Width}.png"),
            FullPage = true,
        });
        var axe = await page.RunAxe();
        axe.Violations.ShouldBeEmpty(string.Join("; ", axe.Violations.Select(v => $"{v.Id}: {v.Help}")));
    }

    /// <summary>True when a stylesheet resolved with rules in it (a 404 or an empty body parses to zero rules).</summary>
    private static Task<bool> StylesheetLoadedAsync(IPage page)
        => page.EvaluateAsync<bool>("() => Array.from(document.styleSheets).some(s => s.href && s.cssRules.length > 0)");
}