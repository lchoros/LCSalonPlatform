using Deque.AxeCore.Playwright;
using Microsoft.Playwright;
using Salon.Tests.E2E.Infrastructure;

namespace Salon.Tests.E2E.Booking;

/// <summary>Home → "Book an appointment" in one tap on a phone and on a desktop: the one page that lists the services with their prices (ADR 0094); it renders, is axe-clean and does not scroll sideways. The old <c>/services</c> address leads to it.</summary>
public class ListServicesE2ETests(KestrelAppFixture app) : IClassFixture<KestrelAppFixture>
{
    private const string Slug = "studio-20";

    private static readonly (string Name, int Minutes, decimal Price)[] Services =
    [
        ("Cut & blow-dry", 45, 45m),
        ("Full head colour", 90, 85m),
        ("Beard trim", 20, 15m),
    ];

    [Theory]
    [InlineData("mobile", 390, 844)]
    [InlineData("desktop", 1280, 800)]
    public async Task The_salon_address_opens_on_the_price_list(string label, int width, int height)
    {
        await app.EnsureTenantAsync(Slug, "Studio 20", Services);
        await using var context = await app.Browser.NewContextAsync(new BrowserNewContextOptions
        {
            ViewportSize = new ViewportSize { Width = width, Height = height },
        });
        var page = await context.NewPageAsync();

        // The salon's address opens on the list (ADR 0139), which is also where a booking starts (ADR 0094, stage 4).
        await page.GotoAsync(app.TenantUrl(Slug) + "/");
        await page.ReachAsync("**/book");

        // CI builds no Tailwind output yet, so layout is only asserted when the stylesheet is present.
        var styled = await StylesheetLoadedAsync(page);

        var rows = page.GetByTestId("book-service");
        (await rows.CountAsync()).ShouldBe(Services.Length);
        (await rows.Nth(0).TextContentAsync()).ShouldNotBeNull().ShouldContain("Cut & blow-dry");
        (await page.GetByTestId("service-price").AllTextContentsAsync()).ShouldBe(["£45.00", "£85.00", "£15.00"]);
        (await page.GetByTestId("service-duration").First.TextContentAsync()).ShouldBe("45 min");

        // The old address of the price list still leads somewhere: here.
        await page.GotoAsync(app.TenantUrl(Slug) + "/services");
        await page.ReachAsync("**/book");
        (await rows.CountAsync()).ShouldBe(Services.Length);

        if (styled)
        {
            // No horizontal scroll: the document is never wider than the viewport.
            (await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth")).ShouldBeLessThanOrEqualTo(width);
        }

        await page.ScreenshotAsync(new PageScreenshotOptions
        {
            Path = Path.Combine(KestrelAppFixture.ScreenshotDirectory, $"services-{label}-{width}.png"),
            FullPage = true,
        });

        var axe = await page.RunAxe();
        axe.Violations.ShouldBeEmpty(string.Join("; ", axe.Violations.Select(v => $"{v.Id}: {v.Help}")));
    }

    /// <summary>True when a stylesheet resolved with rules in it (a 404 or an empty body parses to zero rules).</summary>
    private static Task<bool> StylesheetLoadedAsync(IPage page)
        => page.EvaluateAsync<bool>("() => Array.from(document.styleSheets).some(s => s.href && s.cssRules.length > 0)");
}