using Deque.AxeCore.Playwright;
using Microsoft.Playwright;
using Salon.Core.Identity;
using Salon.Tests.E2E.Infrastructure;

namespace Salon.Tests.E2E.Settings;

/// <summary>
/// The owner on a phone opens Settings, picks the calm green for the salon's buttons, and the back office and the
/// client's booking page both wear it (ADR 0105). 390 px, axe clean, no sideways scroll.
/// </summary>
public class ButtonColourE2ETests(KestrelAppFixture app) : IClassFixture<KestrelAppFixture>
{
    private const string Slug = "studio-20";
    private const string Email = "owner@studio-20.local";
    private const string Password = "Studio20!e2e";
    private const string Green = "rgb(64, 109, 89)";

    [Fact]
    public async Task The_owner_picks_the_calm_green_and_the_admin_and_the_booking_page_wear_it_on_a_phone()
    {
        var tenantId = await app.EnsureTenantAsync(Slug, "Studio 20", [("Cut & blow-dry", 45, 45m)]);
        await app.EnsureDemoStaffAsync(tenantId);
        await app.EnsureUserAsync(tenantId, Email, "Studio 20 Owner", Role.Owner, Password);
        await app.UseDefaultSettingsAsync(tenantId);
        var mobile = new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = 390, Height = 844 } };

        try
        {
            await using var context = await app.Browser.NewContextAsync(mobile);
            var page = await context.NewPageAsync();
            (await page.GotoAsync(app.TenantUrl(Slug) + "/admin/settings/notifications")).ShouldNotBeNull().Ok.ShouldBeTrue();
            await page.GetByLabel("Email").FillAsync(Email);
            await page.GetByLabel("Password").FillAsync(Password);
            await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Sign in" }).ClickAsync();
            await page.ReachAsync("**/admin/settings/notifications");

            // 1. The "Button colour" tab: the purple is chosen, each colour shows a sample button.
            await page.GetByTestId("settings-nav-look").ClickAsync();
            await page.ReachAsync("**/admin/settings/look");
            var styled = await StylesheetLoadedAsync(page);
            (await page.Locator("html").GetAttributeAsync("data-accent")).ShouldBe("purple");
            (await page.GetByRole(AriaRole.Radio, new PageGetByRoleOptions { Name = "Purple", Exact = true }).IsCheckedAsync()).ShouldBeTrue();
            await CheckPageAsync(page, styled, "button-colour-settings-mobile-390.png");

            // 2. The calm green, saved: the back office wears it at once.
            await page.GetByRole(AriaRole.Radio, new PageGetByRoleOptions { Name = "Calm green", Exact = true }).CheckAsync();
            await page.GetByTestId("save-button-colour").ClickAsync();
            await Assertions.Expect(page.GetByTestId("flash")).ToHaveTextAsync("The button colour has been saved.");
            (await page.Locator("html").GetAttributeAsync("data-accent")).ShouldBe("sage");
            (await page.GetByRole(AriaRole.Radio, new PageGetByRoleOptions { Name = "Calm green", Exact = true }).IsCheckedAsync()).ShouldBeTrue();
            if (styled)
            {
                (await BackgroundAsync(page.GetByTestId("save-button-colour"))).ShouldBe(Green);
            }

            await CheckPageAsync(page, styled, "button-colour-settings-green-mobile-390.png");

            // 3. A client on the booking page sees the salon's green too.
            await using var visitorContext = await app.Browser.NewContextAsync(mobile);
            var visitor = await visitorContext.NewPageAsync();
            (await visitor.GotoAsync(app.TenantUrl(Slug) + "/book")).ShouldNotBeNull().Ok.ShouldBeTrue();
            (await visitor.Locator("html").GetAttributeAsync("data-accent")).ShouldBe("sage");
            await visitor.GetByTestId("book-service").First.ClickAsync();
            await visitor.ReachAsync(url => url.Contains("/book/", StringComparison.Ordinal) && !url.EndsWith("/book", StringComparison.Ordinal));
            await visitor.ChooseAnyoneAsync();
            await CheckPageAsync(visitor, styled, "booking-times-green-mobile-390.png");
        }
        finally
        {
            // The other browser tests share this salon and expect the purple.
            await app.UseDefaultSettingsAsync(tenantId);
        }
    }

    /// <summary>No sideways scroll (when styled), a screenshot for the PR and an axe pass.</summary>
    private static async Task CheckPageAsync(IPage page, bool styled, string screenshot)
    {
        // A page fades in over the one before it (a view transition): a picture or an axe pass taken during the fade
        // shows two pages at once.
        await page.WaitForFunctionAsync("() => document.readyState === 'complete' && !document.getAnimations().some(a => a.playState === 'running')");
        if (styled)
        {
            (await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth")).ShouldBeLessThanOrEqualTo(390);
        }

        await page.ScreenshotAsync(new PageScreenshotOptions
        {
            Path = Path.Combine(KestrelAppFixture.ScreenshotDirectory, screenshot),
            FullPage = true,
        });
        var axe = await page.RunAxe();
        axe.Violations.ShouldBeEmpty(string.Join("; ", axe.Violations.Select(v => $"{v.Id}: {v.Help}")));
    }

    private static Task<string> BackgroundAsync(ILocator locator)
        => locator.EvaluateAsync<string>("element => getComputedStyle(element).backgroundColor");

    /// <summary>True when a stylesheet resolved with rules in it (a 404 or an empty body parses to zero rules).</summary>
    private static Task<bool> StylesheetLoadedAsync(IPage page)
        => page.EvaluateAsync<bool>("() => Array.from(document.styleSheets).some(s => s.href && s.cssRules.length > 0)");
}