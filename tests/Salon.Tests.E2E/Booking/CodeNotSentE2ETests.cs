using System.Globalization;
using Deque.AxeCore.Playwright;
using Microsoft.Playwright;
using Salon.Tests.E2E.Infrastructure;

namespace Salon.Tests.E2E.Booking;

/// <summary>
/// ADR 0120 on a 390 px phone: the text provider is down for a moment when the client presses "Send code". They stay
/// on their details with a plain sentence and everything they typed, press the button again, get the code and book.
/// </summary>
public class CodeNotSentE2ETests(KestrelAppFixture app) : IClassFixture<KestrelAppFixture>
{
    private const string Slug = "studio-20";
    private const int Width = 390;
    private const string NotSent = "We could not send your code just now. Please try again in a moment.";

    private static readonly (string Name, int Minutes, decimal Price)[] Services =
    [
        ("Cut & blow-dry", 45, 45m),
        ("Beard trim", 20, 15m),
    ];

    [Fact]
    public async Task A_code_that_could_not_be_sent_leaves_the_client_on_the_form_and_the_second_press_books()
    {
        await app.ClearBookingDataAsync(Slug);
        var tenantId = await app.EnsureTenantAsync(Slug, "Studio 20", Services);
        await app.EnsureDemoStaffAsync(tenantId);
        await app.UseDefaultSettingsAsync(tenantId);
        try
        {
            // Unique per run: the per-phone code limit is three an hour and earlier runs may have used the number.
            var suffix = Random.Shared.Next(100_000, 999_999).ToString(CultureInfo.InvariantCulture);
            var phoneE164 = "+447700" + suffix;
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
            await page.GetByLabel("First name", new PageGetByLabelOptions { Exact = true }).FillAsync("Olivia");
            await page.GetByLabel("Last name", new PageGetByLabelOptions { Exact = true }).FillAsync("Brown");
            await page.GetByLabel("Mobile number", new PageGetByLabelOptions { Exact = true }).FillAsync("07700 " + suffix);
            await page.GetByTestId("marketing-consent").CheckAsync();

            // The provider refuses the first text.
            app.Sms.FailNext();
            await page.GetByTestId("submit-details").TapAsync();
            var summary = page.Locator("[data-testid=details-form] [role=alert]");
            await Assertions.Expect(summary).ToContainTextAsync(NotSent);
            page.Url.ShouldNotContain("/verify/", Case.Sensitive, "the client is still on the details");
            (await page.GetByLabel("First name", new PageGetByLabelOptions { Exact = true }).InputValueAsync()).ShouldBe("Olivia");
            (await page.GetByLabel("Last name", new PageGetByLabelOptions { Exact = true }).InputValueAsync()).ShouldBe("Brown");
            (await page.GetByLabel("Mobile number", new PageGetByLabelOptions { Exact = true }).InputValueAsync()).ShouldBe("07700 " + suffix);
            (await page.GetByTestId("marketing-consent").IsCheckedAsync()).ShouldBeTrue();
            app.Sms.LastCodeFor(phoneE164).ShouldBeNull("nothing reached the phone");
            await CaptureAsync(page, "book-code-not-sent-mobile-390.png");

            // The same button again: the code comes, and it books.
            await page.GetByTestId("submit-details").TapAsync();
            await page.ReachAsync("**/book/verify/*");
            var code = app.Sms.LastCodeFor(phoneE164).ShouldNotBeNull("the second press texted the code");
            await page.GetByTestId("code").FillAsync(code);
            await page.GetByTestId("submit-code").TapAsync();
            await page.ReachAsync("**/book/done/*");
            (await page.GetByTestId("done-title").TextContentAsync()).ShouldBe("Your appointment is booked");
        }
        finally
        {
            // Other classes replace this salon's services and staff; the booking must not hold a foreign key on them.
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
}