using System.Globalization;
using System.Text.RegularExpressions;
using Deque.AxeCore.Playwright;
using Microsoft.Playwright;
using Salon.Core.Identity;
using Salon.Tests.E2E.Infrastructure;

namespace Salon.Tests.E2E.Identity;

/// <summary>
/// A stylist on a phone who forgot their password gets back in (ADR 0145): "Forgot password?" under the sign-in form,
/// their email, the link from the email on the salon's own address, a new password typed twice, then the ordinary
/// sign-in. Every page fits 390 px, is axe clean and is captured for the owner.
/// </summary>
public partial class ForgotPasswordE2ETests(KestrelAppFixture app) : IClassFixture<KestrelAppFixture>
{
    private const string Slug = "studio-20";
    private const int Width = 390;

    [Fact]
    public async Task A_stylist_on_a_phone_sets_a_new_password_from_the_emailed_link_and_signs_in_with_it()
    {
        var tenantId = await app.EnsureTenantAsync(Slug, "Studio 20", [("Cut & blow-dry", 45, 45m)]);
        var suffix = Random.Shared.Next(100_000, 999_999).ToString(CultureInfo.InvariantCulture);
        var email = $"sam-{suffix}@studio-20.local";
        await app.EnsureUserAsync(tenantId, email, $"Sam {suffix}", Role.Staff, "Forgotten-pass-9");

        await using var context = await app.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = Width, Height = 844 } });
        var page = await context.NewPageAsync();

        // 1. Under the sign-in form.
        (await page.GotoAsync($"{app.TenantUrl(Slug)}/account/login")).ShouldNotBeNull().Ok.ShouldBeTrue();
        await page.GetByTestId("forgot-password-link").ClickAsync();
        await page.ReachAsync("**/account/forgot-password");
        await Assertions.Expect(page.GetByTestId("forgot-form")).ToBeVisibleAsync();
        await CheckAsync(page, "forgot-password-mobile-390.png");

        // 2. Their email; the answer would be the same for any email.
        await page.GetByLabel("Email").FillAsync(email);
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Send the link" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("reset-sent")).ToBeVisibleAsync();
        await CheckAsync(page, "forgot-password-sent-mobile-390.png");

        // 3. The link from the email, opened on this test host's port.
        var message = app.Emails.Messages.Last(m => m.To == email);
        var link = LinkPattern().Match(message.TextBody ?? string.Empty);
        link.Success.ShouldBeTrue("the email holds no reset link");
        await page.GotoAsync(app.TenantUrl(Slug) + new Uri(link.Value).PathAndQuery);
        await Assertions.Expect(page.GetByTestId("reset-form")).ToBeVisibleAsync();
        await CheckAsync(page, "reset-password-mobile-390.png");

        await page.GetByLabel("New password").FillAsync("Remembered-pass-9");
        await page.GetByLabel("Type it again").FillAsync("Remembered-pass-9");
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Save the new password" }).ClickAsync();

        // 4. Back at the sign-in form, which says so; the new password signs in.
        await Assertions.Expect(page.GetByTestId("password-changed")).ToBeVisibleAsync();
        await page.GetByLabel("Email").FillAsync(email);
        await page.GetByLabel("Password").FillAsync("Remembered-pass-9");
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Sign in" }).ClickAsync();
        await page.ReachAsync(url => new Uri(url).AbsolutePath == "/admin");
    }

    private static async Task CheckAsync(IPage page, string screenshot)
    {
        (await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth")).ShouldBeLessThanOrEqualTo(Width);
        await page.ScreenshotAsync(new PageScreenshotOptions { Path = Path.Combine(KestrelAppFixture.ScreenshotDirectory, screenshot), FullPage = true });
        var axe = await page.RunAxe();
        axe.Violations.ShouldBeEmpty(string.Join("; ", axe.Violations.Select(v => $"{v.Id}: {v.Help}")));
    }

    [GeneratedRegex(@"https?://[^\s""<]+/account/reset-password\?token=[A-Za-z0-9_-]{43}")]
    private static partial Regex LinkPattern();
}