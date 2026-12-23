using System.Globalization;
using System.Text.RegularExpressions;
using Deque.AxeCore.Playwright;
using Microsoft.Playwright;
using NodaTime;
using Salon.Tests.E2E.Infrastructure;

namespace Salon.Tests.E2E.Booking;

/// <summary>
/// Signing in on the booking's last step by email, on a 390 px phone (ADR 0140): a client the salon already knows picks
/// a service and a time, taps "Sign in", types their email address, opens the link from their "inbox" (the recording
/// sender), lands back on the step with their name on it, and books with one button. Nothing is texted at all. Every new
/// screen is captured, passes axe and does not scroll sideways.
/// </summary>
public partial class BookingSignInByEmailE2ETests(EmailSignInAppFixture app) : IClassFixture<EmailSignInAppFixture>
{
    private const string Slug = "studio-20";
    private const int Width = 390;

    [Fact]
    public async Task A_known_client_signs_in_by_email_on_the_last_step_and_books_with_one_button()
    {
        await app.ClearBookingDataAsync(Slug);
        var tenantId = await app.EnsureTenantAsync(Slug, "Studio 20", [("Cut & blow-dry", 45, 45m)]);
        await app.EnsureDemoStaffAsync(tenantId);
        await app.UseDefaultSettingsAsync(tenantId);
        // An address and a number no earlier run can have left behind: an address gets three links an hour.
        var digits = Random.Shared.Next(100_000, 999_999).ToString(CultureInfo.InvariantCulture);
        var phoneE164 = "+447700" + digits;
        var email = $"wren{digits}@example.test";
        var lastName = "Regular" + digits;
        await app.AddVisitAsync(tenantId, "Wren", lastName, Duration.FromDays(20), deposit: 0m, email: email, phoneE164: phoneE164);

        try
        {
            await using var context = await app.Browser.NewContextAsync(new BrowserNewContextOptions
            {
                ViewportSize = new ViewportSize { Width = Width, Height = 844 },
                IsMobile = true,
                HasTouch = true,
            });
            var page = await context.NewPageAsync();

            // 1. Service and time, as anybody.
            (await page.GotoAsync(app.TenantUrl(Slug) + "/book")).ShouldNotBeNull().Ok.ShouldBeTrue();
            await page.GetByTestId("book-service").First.TapAsync();
            await page.ReachAsync(url => url.Contains("/book/", StringComparison.Ordinal) && !url.EndsWith("/book", StringComparison.Ordinal));
            await page.ChooseAnyoneAsync();
            await page.GetByTestId("slot").First.TapAsync();
            await page.GetByTestId("continue").TapAsync();
            await page.ReachAsync("**/details?*");
            var step = page.Url;

            // 2. The last step offers signing in by email next to the form, whose code still goes by text.
            await Assertions.Expect(page.GetByTestId("sign-in-offer")).ToBeVisibleAsync();
            await CaptureAsync(page, "book-sign-in-offer-email-mobile-390.png");
            await page.GetByTestId("sign-in-link").TapAsync();
            await page.ReachAsync("**/my-bookings/link?*");

            // 3. The address; the page says the link went and keeps the way back to the booking.
            await page.GetByTestId("portal-contact").FillAsync(email);
            await page.GetByTestId("portal-send-link").TapAsync();
            await page.ReachAsync("**/my-bookings/link?*");
            await Assertions.Expect(page.GetByTestId("portal-flash")).ToBeVisibleAsync();
            await Assertions.Expect(page.GetByTestId("portal-back-to-booking")).ToBeVisibleAsync();
            await CaptureAsync(page, "book-sign-in-link-sent-mobile-390.png");

            // 4. The link from the "inbox" opens the very step that was left, signed in.
            var message = app.Emails.Messages.Last(m => m.To == email);
            var link = LinkWithReturn().Match(message.TextBody!).Value;
            link.ShouldNotBeNullOrEmpty(message.TextBody);
            // The email names the salon's public address; the walk's app listens on its own port, so only the path and the way back are kept.
            await page.GotoAsync(app.TenantUrl(Slug) + new Uri(link).PathAndQuery);
            await page.ReachAsync("**/details?*");
            page.Url.ShouldBe(step);
            (await page.GetByTestId("signed-in-name").TextContentAsync()).ShouldBe("Wren " + lastName);
            (await page.GetByLabel("Mobile number", new PageGetByLabelOptions { Exact = true }).CountAsync()).ShouldBe(0);
            await CaptureAsync(page, "book-signed-in-after-link-mobile-390.png");

            // 5. One button books, and nothing was texted on the way.
            await page.GetByTestId("submit-confirm").TapAsync();
            await page.ReachAsync("**/book/done/*");
            app.Sms.Messages.ShouldNotContain(m => m.ToE164 == phoneE164 && m.Body.Contains("code", StringComparison.OrdinalIgnoreCase), "signing in by email never costs a text");
        }
        finally
        {
            // Other classes replace this salon's services and staff; the visits must not hold a foreign key on them.
            await app.ClearBookingDataAsync(Slug);
        }
    }

    /// <summary>Full-page screenshot, no sideways scroll (when the stylesheet is present), axe clean.</summary>
    private static async Task CaptureAsync(IPage page, string fileName)
    {
        await page.SettleBookingAsync();
        if (await page.EvaluateAsync<bool>("() => Array.from(document.styleSheets).some(s => s.href && s.cssRules.length > 0)"))
        {
            (await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth")).ShouldBeLessThanOrEqualTo(Width, fileName);
        }

        await page.ScreenshotAsync(new PageScreenshotOptions { Path = Path.Combine(KestrelAppFixture.ScreenshotDirectory, fileName), FullPage = true });
        var axe = await page.RunAxe();
        axe.Violations.ShouldBeEmpty(fileName + ": " + string.Join("; ", axe.Violations.Select(v => $"{v.Id}: {v.Help}")));
    }

    [GeneratedRegex(@"https?://[^\s""<]+/my-bookings/link/[A-Za-z0-9_-]{43}\?return=[^\s""<]+")]
    private static partial Regex LinkWithReturn();
}
