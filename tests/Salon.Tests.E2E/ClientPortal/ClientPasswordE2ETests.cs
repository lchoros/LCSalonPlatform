using System.Globalization;
using System.Text.RegularExpressions;
using Deque.AxeCore.Playwright;
using Microsoft.Playwright;
using Salon.Tests.E2E.Infrastructure;

namespace Salon.Tests.E2E.ClientPortal;

/// <summary>
/// ADR 0159 on a 390 px phone. A new client makes an account in the middle of a booking and books, signs out, signs in
/// with the password on another phone without a code, and chooses a new password after forgetting it.
/// </summary>
public partial class ClientPasswordE2ETests(ClientPasswordsAppFixture app) : IClassFixture<ClientPasswordsAppFixture>
{
    private const string Slug = "studio-20";
    private const int Width = 390;
    private const string Password = "Correct-horse-9";
    private const string NewPassword = "Even-better-10";

    private static readonly (string Name, int Minutes, decimal Price)[] Services =
    [
        ("Cut & blow-dry", 45, 45m),
        ("Beard trim", 20, 15m),
    ];

    [Fact]
    public async Task A_client_makes_an_account_while_booking_and_signs_in_with_the_password_on_another_phone()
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
                await CaptureAsync(page, "client-password-get-started-mobile-390.png");
                await page.GetByTestId("get-started-password").TapAsync();
                await page.ReachAsync("**/my-bookings/password?*");
                await CaptureAsync(page, "client-password-sign-in-mobile-390.png");
                await page.GetByTestId("create-account").TapAsync();
                await page.ReachAsync("**/my-bookings/account?*");
                (await page.GetByTestId("account-title").TextContentAsync()).ShouldBe("Create account");
                await CaptureAsync(page, "client-password-create-mobile-390.png");
                await ProveAsync(page, address);

                await page.GetByLabel("First name", new PageGetByLabelOptions { Exact = true }).FillAsync("Olivia");
                await page.GetByLabel("Last name", new PageGetByLabelOptions { Exact = true }).FillAsync("Brown");
                await page.GetByLabel("Mobile number", new PageGetByLabelOptions { Exact = true }).FillAsync("07700 " + suffix);
                await page.GetByLabel("Password", new PageGetByLabelOptions { Exact = true }).FillAsync(Password);
                await CaptureAsync(page, "client-password-choose-mobile-390.png");
                await page.GetByTestId("save-password").TapAsync();

                await page.ReachAsync("**/details?*");
                (await page.GetByTestId("signed-in-name").TextContentAsync()).ShouldBe("Olivia Brown");
                await page.GetByTestId("submit-confirm").TapAsync();
                await page.ReachAsync("**/book/done/*");

                await page.GotoAsync(app.TenantUrl(Slug) + "/my-bookings");
                await CaptureAsync(page, "client-password-visits-mobile-390.png");
                await page.GetByTestId("portal-sign-out").TapAsync();
                await page.ReachAsync("**/my-bookings/password");
                (await page.GetByTestId("portal-flash").TextContentAsync()).ShouldBe("You have signed out.");
            }

            await using (var another = await PhoneAsync())
            {
                var page = await another.NewPageAsync();
                await page.GotoAsync(app.TenantUrl(Slug) + "/my-bookings");
                await SignInAsync(page, address, "not-the-password");
                await page.GetByTestId("password-wrong").WaitForAsync();
                await CaptureAsync(page, "client-password-wrong-mobile-390.png");
                await SignInAsync(page, address, Password);
                await page.ReachAsync("**/my-bookings");
                await page.GetByTestId("portal-visit").First.WaitForAsync();
                app.Emails.Messages.Count(m => m.To == address && SixDigits().IsMatch(m.Subject + m.TextBody) && m.Subject!.Contains("code", StringComparison.Ordinal)).ShouldBe(1, "no code at sign-in");
            }

            await using (var forgetful = await PhoneAsync())
            {
                var page = await forgetful.NewPageAsync();
                await page.GotoAsync(app.TenantUrl(Slug) + "/my-bookings/password");
                await page.GetByTestId("forgot-password").TapAsync();
                await page.ReachAsync("**/my-bookings/forgot-password");
                await ProveAsync(page, address);
                (await page.GetByTestId("account-of").TextContentAsync()).ShouldBe("This is the account of Olivia Brown.");
                await page.GetByLabel("Password", new PageGetByLabelOptions { Exact = true }).FillAsync(NewPassword);
                await CaptureAsync(page, "client-password-new-mobile-390.png");
                await page.GetByTestId("save-password").TapAsync();
                await page.ReachAsync("**/my-bookings");
                (await page.GetByTestId("portal-flash").TextContentAsync()).ShouldBe("Your password is saved.");
                await page.GetByTestId("portal-visit").First.WaitForAsync();
            }

            app.Sms.Messages.ShouldNotContain(m => m.ToE164 == "+447700" + suffix && SixDigits().IsMatch(m.Body), "no code is texted");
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
        await page.TapSlotAsync(slot);
        await page.GetByTestId("continue").TapAsync();
    }

    private async Task ProveAsync(IPage page, string address)
    {
        await page.GetByLabel("Email", new PageGetByLabelOptions { Exact = true }).FillAsync(address);
        await page.GetByTestId("account-send-code").TapAsync();
        await page.ReachAsync(url => CodePage().IsMatch(url));
        await page.GetByTestId("code").FillAsync(SixDigits().Match(app.Emails.Messages.Last(m => m.To == address).TextBody!).Value);
        await page.GetByTestId("submit-code").TapAsync();
        await page.ReachAsync(url => url.Contains("/my-bookings/account/password", StringComparison.Ordinal));
    }

    private static async Task SignInAsync(IPage page, string address, string password)
    {
        await page.GetByLabel("Email", new PageGetByLabelOptions { Exact = true }).FillAsync(address);
        await page.GetByLabel("Password", new PageGetByLabelOptions { Exact = true }).FillAsync(password);
        await page.GetByTestId("password-submit").TapAsync();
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

    [GeneratedRegex(@"/my-bookings/account/[0-9a-f-]{36}")]
    private static partial Regex CodePage();
}
