using System.Globalization;
using Deque.AxeCore.Playwright;
using Microsoft.Playwright;
using NodaTime.Text;
using Salon.Tests.E2E.Infrastructure;

namespace Salon.Tests.E2E.Booking;

/// <summary>
/// Start times that suit the diary (ADR 0111), on a 390 px phone: the salon has the setting on and Anna's visit ends
/// at 10:20 tomorrow, so the time page offers 10:20 (off the quarter hours) and not 10:30 or 10:45, which would leave
/// ten and twenty-five minutes nobody can book. The client books 10:20 through to the confirmation.
/// </summary>
public class TidyStartTimesE2ETests(TidyStartTimesAppFixture app) : IClassFixture<TidyStartTimesAppFixture>
{
    private const string Slug = "tidy-studio";
    private const int Width = 390;

    [Fact]
    public async Task A_client_on_a_phone_books_the_time_straight_after_another_visit()
    {
        var (serviceId, day) = await app.UseTidySalonAsync(Slug, "Tidy Studio");
        try
        {
            var suffix = Random.Shared.Next(100_000, 999_999).ToString(CultureInfo.InvariantCulture);
            await using var context = await app.Browser.NewContextAsync(new BrowserNewContextOptions
            {
                ViewportSize = new ViewportSize { Width = Width, Height = 844 },
                IsMobile = true,
                HasTouch = true,
            });
            var page = await context.NewPageAsync();

            (await page.GotoAsync($"{app.TenantUrl(Slug)}/book/{serviceId}?date={LocalDatePattern.Iso.Format(day)}")).ShouldNotBeNull().Ok.ShouldBeTrue();
            await page.ChooseAnyoneAsync();
            await page.SettleBookingAsync();

            var times = (await page.GetByTestId("slot").AllTextContentsAsync()).Select(t => t.Trim()).ToList();
            times.ShouldContain("10:20", "flush after the visit that ends at 10:20");
            times.ShouldNotContain("10:30", "ten minutes would be left before it");
            times.ShouldNotContain("10:45", "twenty-five minutes would be left before it");
            times.ShouldContain("11:00");
            await CaptureAsync(page, "book-tidy-times-mobile-390.png");

            await page.GetByTestId("slot").Filter(new LocatorFilterOptions { HasText = "10:20" }).TapAsync();
            await Assertions.Expect(page.GetByTestId("continue")).ToHaveCountAsync(1);
            await page.SettleBookingAsync();
            await page.GetByTestId("continue").TapAsync();
            await page.ReachAsync("**/details?*");

            (await page.GetByTestId("summary-when").TextContentAsync()).ShouldNotBeNull().ShouldContain("10:20");
            await page.GetByLabel("First name", new PageGetByLabelOptions { Exact = true }).FillAsync("Olivia");
            await page.GetByLabel("Last name", new PageGetByLabelOptions { Exact = true }).FillAsync("Brown");
            await page.GetByLabel("Mobile number", new PageGetByLabelOptions { Exact = true }).FillAsync("07700 " + suffix);
            await page.GetByTestId("submit-details").TapAsync();
            await page.ReachAsync("**/book/verify/*");

            var code = app.Sms.LastCodeFor("+447700" + suffix).ShouldNotBeNull("the code went to the typed number");
            await page.GetByTestId("code").FillAsync(code);
            await page.GetByTestId("submit-code").TapAsync();
            await page.ReachAsync("**/book/done/*");

            (await page.GetByTestId("done-title").TextContentAsync()).ShouldBe("Your appointment is booked");
            (await page.GetByTestId("done-when").TextContentAsync()).ShouldNotBeNull().ShouldContain("10:20");
            await CaptureAsync(page, "book-tidy-done-mobile-390.png");
        }
        finally
        {
            await app.ClearBookingDataAsync(Slug);
        }
    }

    /// <summary>Full-page screenshot once the page has settled, no horizontal scroll (when the stylesheet is present), axe clean.</summary>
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
}