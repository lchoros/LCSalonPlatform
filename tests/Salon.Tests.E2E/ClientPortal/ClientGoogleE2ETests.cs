using System.Globalization;
using Deque.AxeCore.Playwright;
using Microsoft.Playwright;
using Salon.Tests.E2E.Infrastructure;
using Salon.Web.Framework.ClientPortal;

namespace Salon.Tests.E2E.ClientPortal;

/// <summary>
/// ADR 0163 on a 390 px phone, through three hosts as in life: the salon's, Google's (a pretend one) and the platform's.
/// A new client changes their mind at Google, comes back, signs in with it in the middle of a booking and books; on
/// another phone Google alone is enough.
/// </summary>
public class ClientGoogleE2ETests(ClientGoogleAppFixture app) : IClassFixture<ClientGoogleAppFixture>
{
    private const string Slug = "studio-20";
    private const int Width = 390;

    private static readonly (string Name, int Minutes, decimal Price)[] Services =
    [
        ("Cut & blow-dry", 45, 45m),
        ("Beard trim", 20, 15m),
    ];

    [Fact]
    public async Task A_new_client_books_with_google_and_signs_in_with_it_on_another_phone()
    {
        app.UseOwnPort();
        await app.ClearBookingDataAsync(Slug);
        var tenantId = await app.EnsureTenantAsync(Slug, "Studio 20", Services);
        await app.EnsureDemoStaffAsync(tenantId);
        await app.UseDefaultSettingsAsync(tenantId);
        try
        {
            var suffix = Random.Shared.Next(100_000, 999_999).ToString(CultureInfo.InvariantCulture);
            app.Google.Account = new GoogleAccount($"olivia{suffix}@gmail.com", true, "Olivia", "Brown");

            await using (var first = await PhoneAsync())
            {
                var page = await first.NewPageAsync();
                await ChooseTimeAsync(page);
                await page.ReachAsync("**/start?*");
                await page.GetByTestId("get-started-password").TapAsync();
                await page.ReachAsync("**/my-bookings/password?*");
                var button = page.GetByTestId("continue-google");
                (await button.InnerTextAsync()).Trim().ShouldBe("Continue with Google");
                (await button.Locator("img").EvaluateAsync<int>("i => i.naturalWidth")).ShouldBeGreaterThan(0, "the G is there");
                await CaptureAsync(page, "client-google-sign-in-mobile-390.png");

                await button.TapAsync();
                await page.GetByTestId("pretend-cancel").TapAsync();
                await page.ReachAsync("**/my-bookings/password?*");
                (await page.GetByTestId("portal-problem").TextContentAsync()).ShouldNotBeNull().ShouldStartWith("You didn't finish signing in with Google.");
                await CaptureAsync(page, "client-google-cancelled-mobile-390.png");

                await page.GetByTestId("create-account").TapAsync();
                await page.ReachAsync("**/my-bookings/account?*");
                await CaptureAsync(page, "client-google-create-mobile-390.png");
                await page.GetByTestId("continue-google").TapAsync();
                await page.GetByTestId("pretend-pick").TapAsync();
                await page.ReachAsync("**/my-bookings/account/password?*");
                (await page.GetByLabel("First name", new PageGetByLabelOptions { Exact = true }).InputValueAsync()).ShouldBe("Olivia");
                await page.GetByLabel("Mobile number", new PageGetByLabelOptions { Exact = true }).FillAsync("07700 " + suffix);
                await CaptureAsync(page, "client-google-finish-mobile-390.png");
                await page.GetByTestId("save-password").TapAsync();

                await page.ReachAsync("**/details?*");
                (await page.GetByTestId("signed-in-name").TextContentAsync()).ShouldBe("Olivia Brown");
                await page.GetByTestId("submit-confirm").TapAsync();
                await page.ReachAsync("**/book/done/*");
            }

            await using (var another = await PhoneAsync())
            {
                var page = await another.NewPageAsync();
                await page.GotoAsync(app.TenantUrl(Slug) + "/my-bookings/password");
                await page.GetByTestId("continue-google").TapAsync();
                await page.GetByTestId("pretend-pick").TapAsync();
                await page.ReachAsync("**/my-bookings");
                await page.GetByTestId("portal-visit").First.WaitForAsync();
            }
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

    private async Task ChooseTimeAsync(IPage page)
    {
        (await page.GotoAsync(app.TenantUrl(Slug) + "/book")).ShouldNotBeNull().Ok.ShouldBeTrue();
        await page.GetByTestId("book-service").First.TapAsync();
        await page.ReachAsync(url => url.Contains("/book/", StringComparison.Ordinal) && !url.EndsWith("/book", StringComparison.Ordinal));
        await page.ChooseAnyoneAsync();
        await page.TapSlotAsync(0);
        await page.GetByTestId("continue").TapAsync();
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