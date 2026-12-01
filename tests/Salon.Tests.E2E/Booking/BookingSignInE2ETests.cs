using System.Globalization;
using Deque.AxeCore.Playwright;
using Microsoft.Playwright;
using NodaTime;
using Salon.Tests.E2E.Infrastructure;

namespace Salon.Tests.E2E.Booking;

/// <summary>
/// Signing in on the booking's last step on a 390 px phone (ADR 0102): a client the salon already knows picks a
/// service and a time, taps "Sign in" on the last step, types their number, reads the code from their "phone" (the
/// recording sender), lands back on the step with their name on it, and books with one button: no details typed, no
/// second code. Every new screen is captured, passes axe and does not scroll sideways.
/// </summary>
public class BookingSignInE2ETests(KestrelAppFixture app) : IClassFixture<KestrelAppFixture>
{
    private const string Slug = "studio-20";
    private const int Width = 390;

    [Fact]
    public async Task A_known_client_signs_in_on_the_last_step_and_books_with_one_button()
    {
        await app.ClearBookingDataAsync(Slug);
        var tenantId = await app.EnsureTenantAsync(Slug, "Studio 20", [("Cut & blow-dry", 45, 45m)]);
        await app.EnsureDemoStaffAsync(tenantId);
        await app.UseDefaultSettingsAsync(tenantId);
        // A number no earlier run can have left behind: a number gets three codes an hour.
        var digits = Random.Shared.Next(100_000, 999_999).ToString(CultureInfo.InvariantCulture);
        var phone = "07700 " + digits;
        var phoneE164 = "+447700" + digits;
        var lastName = "Regular" + digits;
        // The card exists because of an earlier visit; that is all the "account" there is.
        await app.AddVisitAsync(tenantId, "Wren", lastName, Duration.FromDays(20), deposit: 0m, phoneE164: phoneE164);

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

            // 2. The last step offers the sign-in next to the form.
            await Assertions.Expect(page.GetByTestId("sign-in-offer")).ToBeVisibleAsync();
            await page.GetByTestId("sign-in-link").TapAsync();
            await page.ReachAsync("**/my-bookings/sign-in?*");

            // 3. The number, then the code read from the "phone". Staying signed in is ticked unless the client says no.
            await page.GetByLabel("Mobile number", new PageGetByLabelOptions { Exact = true }).FillAsync(phone);
            await CaptureAsync(page, "book-sign-in-number-mobile-390.png");
            await page.GetByTestId("portal-send-code").TapAsync();
            await page.ReachAsync("**/my-bookings/code/*");
            page.Url.ShouldNotContain(digits, Case.Sensitive, "nothing personal in an address");
            var code = app.Sms.LastCodeFor(phoneE164).ShouldNotBeNull("the code went to the number the salon knows");
            (await page.GetByTestId("portal-stay-signed-in").IsCheckedAsync()).ShouldBeTrue();
            await page.GetByTestId("portal-code").FillAsync(code);
            await CaptureAsync(page, "book-sign-in-code-mobile-390.png");
            await page.GetByTestId("portal-submit-code").TapAsync();

            // 4. Back on the very step that was left, with the name from the card and nothing to type.
            await page.ReachAsync("**/details?*");
            page.Url.ShouldBe(step);
            (await page.GetByTestId("signed-in-name").TextContentAsync()).ShouldBe("Wren " + lastName);
            (await page.GetByLabel("First name", new PageGetByLabelOptions { Exact = true }).CountAsync()).ShouldBe(0);
            (await page.GetByLabel("Mobile number", new PageGetByLabelOptions { Exact = true }).CountAsync()).ShouldBe(0);
            (await page.ContentAsync()).ShouldNotContain("7700" + digits, Case.Sensitive, "the number is masked");
            await CaptureAsync(page, "book-signed-in-after-code-mobile-390.png");

            // 5. One button books: straight to the confirmation, and no second code was texted.
            var textsBefore = app.Sms.Messages.Count(m => m.ToE164 == phoneE164 && m.Body.Contains("your code is", StringComparison.Ordinal));
            await page.GetByTestId("submit-confirm").TapAsync();
            await page.ReachAsync("**/book/done/*");
            app.Sms.Messages.Count(m => m.ToE164 == phoneE164 && m.Body.Contains("your code is", StringComparison.Ordinal)).ShouldBe(textsBefore);
            textsBefore.ShouldBe(1, "the sign-in's code and no other");

            // The sign-in outlives the browser: about ninety days, bound to the booking flow and the client's own pages.
            var cookies = (await context.CookiesAsync()).Where(c => c.Name == "salon.client").ToList();
            cookies.Select(c => c.Path).Order().ShouldBe(["/book", "/my-bookings"]);
            cookies.ShouldAllBe(c => c.HttpOnly && c.Secure);
            var days = (DateTimeOffset.FromUnixTimeSeconds((long)cookies[0].Expires) - DateTimeOffset.UtcNow).TotalDays;
            days.ShouldBeInRange(89, 91);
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
        // A page that is still fading in from the one before it is not what the client reads.
        await page.SettleBookingAsync();
        if (await page.EvaluateAsync<bool>("() => Array.from(document.styleSheets).some(s => s.href && s.cssRules.length > 0)"))
        {
            (await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth")).ShouldBeLessThanOrEqualTo(Width, fileName);
        }

        await page.ScreenshotAsync(new PageScreenshotOptions { Path = Path.Combine(KestrelAppFixture.ScreenshotDirectory, fileName), FullPage = true });
        var axe = await page.RunAxe();
        axe.Violations.ShouldBeEmpty(fileName + ": " + string.Join("; ", axe.Violations.Select(v => $"{v.Id}: {v.Help}")));
    }
}
