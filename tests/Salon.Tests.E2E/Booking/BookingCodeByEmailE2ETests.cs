using System.Globalization;
using System.Text.RegularExpressions;
using Deque.AxeCore.Playwright;
using Microsoft.Playwright;
using Salon.Tests.E2E.Infrastructure;

namespace Salon.Tests.E2E.Booking;

/// <summary>
/// ADR 0149 on a 390 px phone: with text codes off, as a salon has them, the details say the code goes by email, the
/// code page names the address with its middle hidden, and the code from the email books the visit. Nothing is texted.
/// </summary>
public partial class BookingCodeByEmailE2ETests(EmailCodesAppFixture app) : IClassFixture<EmailCodesAppFixture>
{
    private const string Slug = "studio-20";
    private const int Width = 390;

    private static readonly (string Name, int Minutes, decimal Price)[] Services =
    [
        ("Cut & blow-dry", 45, 45m),
        ("Beard trim", 20, 15m),
    ];

    [Fact]
    public async Task The_code_comes_by_email_and_books_the_visit()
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
            await using var context = await app.Browser.NewContextAsync(new BrowserNewContextOptions
            {
                ViewportSize = new ViewportSize { Width = Width, Height = 844 },
                IsMobile = true,
                HasTouch = true,
            });
            var page = await context.NewPageAsync();

            (await page.GotoAsync(app.TenantUrl(Slug) + "/book")).ShouldNotBeNull().Ok.ShouldBeTrue();
            await page.GetByTestId("book-service").First.TapAsync();
            await page.ReachAsync(url => url.Contains("/book/", StringComparison.Ordinal) && !url.EndsWith("/book", StringComparison.Ordinal));
            await page.ChooseAnyoneAsync();
            await page.GetByTestId("slot").First.TapAsync();
            await page.GetByTestId("continue").TapAsync();
            await page.ReachAsync("**/details?*");

            (await page.GetByTestId("email-hint").TextContentAsync()).ShouldBe("We'll email a 6-digit code to this address to confirm your booking.");
            await page.GetByLabel("First name", new PageGetByLabelOptions { Exact = true }).FillAsync("Olivia");
            await page.GetByLabel("Last name", new PageGetByLabelOptions { Exact = true }).FillAsync("Brown");
            await page.GetByLabel("Mobile number", new PageGetByLabelOptions { Exact = true }).FillAsync("07700 " + suffix);
            await page.GetByLabel("Email", new PageGetByLabelOptions { Exact = true }).FillAsync(address);
            await CaptureAsync(page, "book-details-email-code-mobile-390.png");
            await page.GetByTestId("submit-details").TapAsync();
            await page.ReachAsync("**/book/verify/*");

            (await page.GetByTestId("code-sent-to").TextContentAsync()).ShouldNotBeNull().ShouldContain("o•••@example.test");
            var email = app.Emails.Messages.Last(m => m.To == address);
            var code = SixDigits().Match(email.TextBody!).Value;
            code.Length.ShouldBe(6, "the email carries the code");
            app.Sms.Messages.ShouldNotContain(m => m.ToE164 == "+447700" + suffix, "nothing is texted");
            await CaptureAsync(page, "book-verify-email-code-mobile-390.png");

            await page.GetByTestId("code").FillAsync(code);
            await page.GetByTestId("submit-code").TapAsync();
            await page.ReachAsync("**/book/done/*");
            (await page.GetByTestId("done-title").TextContentAsync()).ShouldBe("Your appointment is booked");
            (await page.GetByRole(AriaRole.Main).InnerTextAsync()).ShouldContain("We're sending you a confirmation.", customMessage: "the code and the confirmation go by email: nothing was texted");
        }
        finally
        {
            await app.ClearBookingDataAsync(Slug);
        }
    }

    [Fact]
    public async Task Back_after_booking_shows_the_confirmation_and_never_the_form()
    {
        await app.ClearBookingDataAsync(Slug);
        var tenantId = await app.EnsureTenantAsync(Slug, "Studio 20", Services);
        await app.EnsureDemoStaffAsync(tenantId);
        await app.UseDefaultSettingsAsync(tenantId);
        try
        {
            var suffix = Random.Shared.Next(100_000, 999_999).ToString(CultureInfo.InvariantCulture);
            var address = $"amelia{suffix}@example.test";
            await using var context = await app.Browser.NewContextAsync(new BrowserNewContextOptions
            {
                ViewportSize = new ViewportSize { Width = Width, Height = 844 },
                IsMobile = true,
                HasTouch = true,
            });
            var page = await context.NewPageAsync();
            (await page.GotoAsync(app.TenantUrl(Slug) + "/book")).ShouldNotBeNull().Ok.ShouldBeTrue();
            await page.GetByTestId("book-service").First.TapAsync();
            await page.ReachAsync(url => url.Contains("/book/", StringComparison.Ordinal) && !url.EndsWith("/book", StringComparison.Ordinal));
            await page.ChooseAnyoneAsync();
            await page.GetByTestId("slot").First.TapAsync();
            await page.GetByTestId("continue").TapAsync();
            await page.ReachAsync("**/details?*");
            await page.GetByLabel("First name", new PageGetByLabelOptions { Exact = true }).FillAsync("Amelia");
            await page.GetByLabel("Last name", new PageGetByLabelOptions { Exact = true }).FillAsync("Green");
            await page.GetByLabel("Mobile number", new PageGetByLabelOptions { Exact = true }).FillAsync("07700 " + suffix);
            await page.GetByLabel("Email", new PageGetByLabelOptions { Exact = true }).FillAsync(address);
            await page.GetByTestId("submit-details").TapAsync();
            await page.ReachAsync("**/book/verify/*");
            var code = SixDigits().Match(app.Emails.Messages.Last(m => m.To == address).TextBody!).Value;
            await page.GetByTestId("code").FillAsync(code);
            await page.GetByTestId("submit-code").TapAsync();
            await page.ReachAsync("**/book/done/*");
            var done = page.Url;

            // Over the code page, then over the details: each time the confirmation, as the browser really goes back.
            for (var step = 1; step <= 2; step++)
            {
                await page.GoBackAsync();
                await page.ReachAsync("**/book/done/*");
                page.Url.ShouldBe(done, $"Back, step {step}");
                (await page.GetByTestId("done-title").TextContentAsync()).ShouldBe("Your appointment is booked");
            }
        }
        finally
        {
            await app.ClearBookingDataAsync(Slug);
        }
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
}