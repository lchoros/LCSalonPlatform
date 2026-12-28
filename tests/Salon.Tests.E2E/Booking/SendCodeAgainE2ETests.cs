using System.Globalization;
using System.Text.RegularExpressions;
using Deque.AxeCore.Playwright;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using NodaTime;
using Salon.Data;
using Salon.Tests.E2E.Infrastructure;

namespace Salon.Tests.E2E.Booking;

/// <summary>
/// "Send again" (ADR 0166) on a 390 px phone: the button rests for a minute, sends another code on the same page, and the
/// earlier code still works. Without scripts a press that comes too early is answered in words.
/// </summary>
public partial class SendCodeAgainE2ETests(GetStartedAppFixture app) : IClassFixture<GetStartedAppFixture>
{
    private const string Slug = "studio-20";
    private const int Width = 390;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_client_whose_email_is_slow_asks_again_and_goes_on_with_the_first_code(bool scripts)
    {
        await app.ClearBookingDataAsync(Slug);
        var tenantId = await app.EnsureTenantAsync(Slug, "Studio 20", [("Cut & blow-dry", 45, 45m)]);
        await app.EnsureDemoStaffAsync(tenantId);
        await app.UseDefaultSettingsAsync(tenantId);
        var suffix = Random.Shared.Next(100_000, 999_999).ToString(CultureInfo.InvariantCulture);
        var address = $"olivia{suffix}@example.test";
        try
        {
            await using var phone = await app.Browser.NewContextAsync(new BrowserNewContextOptions
            {
                ViewportSize = new ViewportSize { Width = Width, Height = 844 },
                IsMobile = true,
                HasTouch = true,
                JavaScriptEnabled = scripts,
            });
            var page = await phone.NewPageAsync();
            await ToCodePageAsync(page, tenantId, address);
            var again = page.GetByTestId("send-again");
            if (scripts)
            {
                await Assertions.Expect(again).ToBeDisabledAsync();
                await CaptureAsync(page, "code-again-wait-mobile-390.png");
                await LetTimePassAsync(tenantId, address, Duration.FromSeconds(56));
                await page.ReloadAsync();
                await Assertions.Expect(again).ToBeDisabledAsync();
                await Assertions.Expect(again).ToBeEnabledAsync(new LocatorAssertionsToBeEnabledOptions { Timeout = 10_000 });
                await CaptureAsync(page, "code-again-ready-mobile-390.png");
            }
            else
            {
                await again.TapAsync();
                await Assertions.Expect(page.GetByTestId("again-problem")).ToContainTextAsync("Please wait");
                app.Emails.Messages.Count(m => m.To == address).ShouldBe(1);
                // The pages cross-fade, and without scripts the document cannot say when it is done.
                await page.WaitForTimeoutAsync(1000);
                await page.ScreenshotAsync(new PageScreenshotOptions { Path = Path.Combine(KestrelAppFixture.ScreenshotDirectory, "code-again-early-no-script-mobile-390.png"), FullPage = true });
                await LetTimePassAsync(tenantId, address, Duration.FromSeconds(61));
            }

            await page.GetByTestId("stay-signed-in").UncheckAsync();
            await again.TapAsync();
            await Assertions.Expect(page.GetByTestId("again-sent")).ToBeVisibleAsync();
            await Assertions.Expect(page.GetByTestId("stay-signed-in")).Not.ToBeCheckedAsync();
            app.Emails.Messages.Count(m => m.To == address).ShouldBe(2);
            if (scripts)
            {
                await CaptureAsync(page, "code-again-sent-mobile-390.png");
                await LetTimePassAsync(tenantId, address, Duration.FromSeconds(61));
                await page.ReloadAsync();
                await again.TapAsync();
                await Assertions.Expect(page.GetByTestId("again-limit")).ToBeVisibleAsync();
                await CaptureAsync(page, "code-again-limit-mobile-390.png");
            }

            await page.GetByTestId("code").FillAsync(SixDigits().Match(app.Emails.Messages.First(m => m.To == address).TextBody!).Value);
            await page.GetByTestId("submit-code").TapAsync();
            await Assertions.Expect(page.GetByTestId("proven-email")).ToContainTextAsync(address);
        }
        finally
        {
            await app.ClearBookingDataAsync(Slug);
        }
    }

    [Fact]
    public async Task An_expired_code_is_replaced_on_its_own_page()
    {
        await app.ClearBookingDataAsync(Slug);
        var tenantId = await app.EnsureTenantAsync(Slug, "Studio 20", [("Cut & blow-dry", 45, 45m)]);
        await app.EnsureDemoStaffAsync(tenantId);
        await app.UseDefaultSettingsAsync(tenantId);
        var address = $"olivia{Random.Shared.Next(100_000, 999_999).ToString(CultureInfo.InvariantCulture)}@example.test";
        try
        {
            await using var phone = await app.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = Width, Height = 844 }, IsMobile = true, HasTouch = true });
            var page = await phone.NewPageAsync();
            await ToCodePageAsync(page, tenantId, address);
            await LetTimePassAsync(tenantId, address, Duration.FromMinutes(11));
            await page.ReloadAsync();
            await Assertions.Expect(page.GetByTestId("verify-message")).ToHaveTextAsync("This code has expired. You need a new one.");
            await CaptureAsync(page, "code-again-expired-mobile-390.png");

            await page.GetByTestId("send-again").TapAsync();

            await Assertions.Expect(page.GetByTestId("code")).ToBeVisibleAsync();
            await page.GetByTestId("code").FillAsync(SixDigits().Match(app.Emails.Messages.Last(m => m.To == address).TextBody!).Value);
            await page.GetByTestId("submit-code").TapAsync();
            await page.ReachAsync("**/details?*");
        }
        finally
        {
            await app.ClearBookingDataAsync(Slug);
        }
    }

    /// <summary>From the address of a free time to the page that asks for the code.</summary>
    private async Task ToCodePageAsync(IPage page, Guid tenantId, string address)
    {
        await using var chooser = await app.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = Width, Height = 844 }, IsMobile = true, HasTouch = true });
        var times = await chooser.NewPageAsync();
        await times.GotoAsync(app.TenantUrl(Slug) + "/book");
        await times.GetByTestId("book-service").First.TapAsync();
        await times.ReachAsync(url => url.Contains("/book/", StringComparison.Ordinal) && !url.EndsWith("/book", StringComparison.Ordinal));
        await times.ChooseAnyoneAsync();
        await times.TapSlotAsync(0);
        await times.GetByTestId("continue").TapAsync();
        await times.ReachAsync("**/start?*");

        await page.GotoAsync(times.Url);
        await page.GetByLabel("Email", new PageGetByLabelOptions { Exact = true }).FillAsync(address);
        await page.GetByTestId("get-started-continue").TapAsync();
        // Not ReachAsync: it asks the document, which answers nothing while scripts are off.
        await Assertions.Expect(page.GetByTestId("code")).ToBeVisibleAsync();
    }

    private Task LetTimePassAsync(Guid tenantId, string address, Duration passed)
        => app.InTenantAsync(tenantId, async services =>
        {
            var db = services.GetRequiredService<SalonDbContext>();
            foreach (var row in await db.PhoneVerifications.Where(v => v.Email == address).ToListAsync())
            {
                row.CreatedAt -= passed;
                row.ExpiresAt -= passed;
            }

            await db.SaveChangesAsync();
        });

    /// <summary>Full-page screenshot, no horizontal scroll (when the stylesheet is present), axe clean.</summary>
    private static async Task CaptureAsync(IPage page, string fileName)
    {
        if (await page.EvaluateAsync<bool>("() => Array.from(document.styleSheets).some(s => s.href && s.cssRules.length > 0)"))
        {
            (await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth")).ShouldBeLessThanOrEqualTo(Width, fileName);
        }

        // The colours of a button that has just become ready are still changing.
        await page.EvaluateAsync("() => Promise.all(document.getAnimations().map(a => a.finished))");
        var axe = await page.RunAxe();
        axe.Violations.ShouldBeEmpty(string.Join("; ", axe.Violations.Select(v => $"{v.Id}: {v.Help}")));
        Directory.CreateDirectory(KestrelAppFixture.ScreenshotDirectory);
        await page.ScreenshotAsync(new PageScreenshotOptions { Path = Path.Combine(KestrelAppFixture.ScreenshotDirectory, fileName), FullPage = true });
    }

    [GeneratedRegex(@"\b\d{6}\b")]
    private static partial Regex SixDigits();
}