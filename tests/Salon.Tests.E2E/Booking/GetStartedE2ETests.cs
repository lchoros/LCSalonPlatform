using System.Globalization;
using System.Text.RegularExpressions;
using Deque.AxeCore.Playwright;
using Microsoft.Playwright;
using Salon.Tests.E2E.Infrastructure;

namespace Salon.Tests.E2E.Booking;

/// <summary>
/// ADR 0153 on a 390 px phone. A new client gives an email address and its code, then name and number, and is booked with
/// no second code. The same client on another phone gives the address and the code and only confirms. Nothing is texted.
/// </summary>
public partial class GetStartedE2ETests(GetStartedAppFixture app) : IClassFixture<GetStartedAppFixture>
{
    private const string Slug = "studio-20";
    private const int Width = 390;

    private static readonly (string Name, int Minutes, decimal Price)[] Services =
    [
        ("Cut & blow-dry", 45, 45m),
        ("Beard trim", 20, 15m),
    ];

    [Fact]
    public async Task A_new_client_registers_while_booking_and_next_time_only_confirms()
    {
        await app.ClearBookingDataAsync(Slug);
        var tenantId = await app.EnsureTenantAsync(Slug, "Studio 20", Services);
        await app.EnsureDemoStaffAsync(tenantId);
        await app.UseDefaultSettingsAsync(tenantId);
        try
        {
            // Unique per run: one address gets three codes an hour, and earlier runs may have used it.
            var suffix = Random.Shared.Next(100_000, 999_999).ToString(CultureInfo.InvariantCulture);
            var address = $"olivia{suffix}@example.test";

            await using (var first = await PhoneAsync())
            {
                var page = await first.NewPageAsync();
                await ChooseTimeAsync(page, slot: 0);
                await page.ReachAsync("**/start?*");
                (await page.GetByTestId("get-started-title").TextContentAsync()).ShouldBe("Get started");
                await CaptureAsync(page, "book-get-started-mobile-390.png");
                await ProveAsync(page, address, "book-get-started-code-mobile-390.png");
                await page.ReachAsync("**/details?*");

                (await page.GetByTestId("proven-email").TextContentAsync()).ShouldNotBeNull().ShouldContain(address);
                await page.GetByLabel("First name", new PageGetByLabelOptions { Exact = true }).FillAsync("Olivia");
                await page.GetByLabel("Last name", new PageGetByLabelOptions { Exact = true }).FillAsync("Brown");
                await page.GetByLabel("Mobile number", new PageGetByLabelOptions { Exact = true }).FillAsync("07700 " + suffix);
                await CaptureAsync(page, "book-get-started-details-mobile-390.png");
                await page.GetByTestId("submit-details").TapAsync();
                await page.ReachAsync("**/book/done/*");
                (await page.GetByTestId("done-title").TextContentAsync()).ShouldBe("Your appointment is booked");
            }

            await using (var another = await PhoneAsync())
            {
                var page = await another.NewPageAsync();
                await ChooseTimeAsync(page, slot: 3);
                await page.ReachAsync("**/start?*");
                await ProveAsync(page, address);
                await page.ReachAsync("**/details?*");

                (await page.GetByTestId("signed-in-name").TextContentAsync()).ShouldBe("Olivia Brown");
                await CaptureAsync(page, "book-get-started-known-mobile-390.png");
                await page.GetByTestId("submit-confirm").TapAsync();
                await page.ReachAsync("**/book/done/*");
                (await page.GetByTestId("done-title").TextContentAsync()).ShouldBe("Your appointment is booked");
            }

            app.Sms.Messages.ShouldNotContain(m => m.ToE164 == "+447700" + suffix, "nothing is texted");
        }
        finally
        {
            await app.ClearBookingDataAsync(Slug);
        }
    }

    private Task<IBrowserContext> PhoneAsync() => app.Browser.NewContextAsync(new BrowserNewContextOptions
    {
        ViewportSize = new ViewportSize { Width = Width, Height = 844 },
        IsMobile = true,
        HasTouch = true,
    });

    private async Task ChooseTimeAsync(IPage page, int slot)
    {
        (await page.GotoAsync(app.TenantUrl(Slug) + "/book")).ShouldNotBeNull().Ok.ShouldBeTrue();
        await page.GetByTestId("book-service").First.TapAsync();
        await page.ReachAsync(url => url.Contains("/book/", StringComparison.Ordinal) && !url.EndsWith("/book", StringComparison.Ordinal));
        await page.ChooseAnyoneAsync();
        await page.GetByTestId("slot").Nth(slot).TapAsync();
        await page.GetByTestId("continue").TapAsync();
    }

    private async Task ProveAsync(IPage page, string address, string? screenshot = null)
    {
        var before = app.Emails.Messages.Count(m => m.To == address);
        await page.GetByLabel("Email", new PageGetByLabelOptions { Exact = true }).FillAsync(address);
        await page.GetByTestId("get-started-continue").TapAsync();
        await page.ReachAsync(url => CodePage().IsMatch(url));
        app.Emails.Messages.Count(m => m.To == address).ShouldBe(before + 1);
        if (screenshot is not null)
        {
            await CaptureAsync(page, screenshot);
        }

        await page.GetByTestId("code").FillAsync(SixDigits().Match(app.Emails.Messages.Last(m => m.To == address).TextBody!).Value);
        await page.GetByTestId("submit-code").TapAsync();
    }

    /// <summary>Full-page screenshot, no horizontal scroll (when the stylesheet is present), axe clean.</summary>
    private static async Task CaptureAsync(IPage page, string fileName)
    {
        if (await page.EvaluateAsync<bool>("() => Array.from(document.styleSheets).some(s => s.href && s.cssRules.length > 0)"))
        {
            (await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth")).ShouldBeLessThanOrEqualTo(Width, fileName);
        }

        var axe = await page.RunAxe();
        axe.Violations.ShouldBeEmpty(string.Join("; ", axe.Violations.Select(v => $"{v.Id}: {v.Help}")));
        Directory.CreateDirectory(KestrelAppFixture.ScreenshotDirectory);
        await page.ScreenshotAsync(new PageScreenshotOptions { Path = Path.Combine(KestrelAppFixture.ScreenshotDirectory, fileName), FullPage = true });
    }

    [GeneratedRegex(@"\b\d{6}\b")]
    private static partial Regex SixDigits();

    [GeneratedRegex(@"/start/[0-9a-f-]{36}\?")]
    private static partial Regex CodePage();
}