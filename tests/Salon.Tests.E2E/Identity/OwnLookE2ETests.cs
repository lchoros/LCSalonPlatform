using System.Globalization;
using Deque.AxeCore.Playwright;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using NodaTime;
using Salon.Core.Appointments;
using Salon.Core.Identity;
using Salon.Core.Settings;
using Salon.Services.Identity;
using Salon.Services.Settings;
using Salon.Tests.E2E.Infrastructure;

namespace Salon.Tests.E2E.Identity;

/// <summary>
/// Light or dark, each person for themselves (ADR 0128). A staff member on a phone turns the back office dark from the
/// menu, signs out and in again and it is still dark, then turns it back. The owner's dark pages (the dashboard, the
/// day list, the calendar, a client card, the till and the settings) pass axe on a phone and at a desk in two button
/// colours, and are captured for the PR. The client's booking page stays light for a person who chose dark.
/// </summary>
public class OwnLookE2ETests(KestrelAppFixture app) : IClassFixture<KestrelAppFixture>
{
    private const string Slug = "studio-20";
    private const string StaffEmail = "night-staff@studio-20.local";
    private const string OwnerEmail = "night-owner@studio-20.local";
    private const string Password = "Studio20!e2e";

    /// <summary>The page behind everything in the dark (stone-50 in the dark layer, #18131d).</summary>
    private const string DarkPage = "rgb(24, 19, 29)";

    /// <summary>The light page (stone-50 of the theme).</summary>
    private const string LightPage = "oklch(0.985 0.001 106.423)";

    [Fact]
    public async Task A_staff_member_on_a_phone_turns_the_back_office_dark_from_the_menu_and_keeps_it_after_signing_in_again()
    {
        var tenantId = await app.EnsureTenantAsync(Slug, "Studio 20", [("Cut & blow-dry", 45, 45m)]);
        await app.EnsureDemoStaffAsync(tenantId);
        await app.EnsureUserAsync(tenantId, StaffEmail, "Night Staff", Role.Staff, Password);
        await app.UseDefaultSettingsAsync(tenantId);
        await using var context = await app.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = 390, Height = 844 } });
        var page = await context.NewPageAsync();
        var root = app.TenantUrl(Slug);

        await SignInAsync(page, root);
        var styled = await StylesheetLoadedAsync(page);
        (await page.Locator("html").GetAttributeAsync("data-theme")).ShouldBeNull("light is the default");

        // 1. Menu, then "Light or dark": two taps on a phone. Dark, saved: the same page comes back dark and says so.
        await page.OpenNavAsync("nav-look");
        await page.ReachAsync("**/admin/look");
        await page.GetByRole(AriaRole.Radio, new PageGetByRoleOptions { Name = "Dark", Exact = true }).CheckAsync();
        await page.GetByTestId("save-own-look").ClickAsync();
        await Assertions.Expect(page.GetByTestId("flash")).ToHaveTextAsync("Saved. Your back office is dark.");
        (await page.Locator("html").GetAttributeAsync("data-theme")).ShouldBe("dark");
        (await page.GetByRole(AriaRole.Radio, new PageGetByRoleOptions { Name = "Dark", Exact = true }).IsCheckedAsync()).ShouldBeTrue();
        await CheckPageAsync(page, styled, 390, "own-look-dark-mobile-390.png", DarkPage);

        // 2. The dashboard is dark too.
        await page.OpenNavAsync("nav-dashboard");
        await page.ReachAsync(url => new Uri(url).AbsolutePath == "/admin");
        (await page.Locator("html").GetAttributeAsync("data-theme")).ShouldBe("dark");
        await CheckPageAsync(page, styled, 390, "own-look-dashboard-staff-dark-mobile-390.png", DarkPage);

        // 3. Signed out, the salon's page is light; signed in again, the back office is still dark.
        await page.OpenNavAsync("sign-out");
        // Signing out goes to the salon's address, which opens on its services (ADR 0139).
        await page.ReachAsync(url => new Uri(url).AbsolutePath == "/book");
        (await page.Locator("html").GetAttributeAsync("data-theme")).ShouldBeNull();
        await SignInAsync(page, root);
        (await page.Locator("html").GetAttributeAsync("data-theme")).ShouldBe("dark");
        if (styled)
        {
            (await BackgroundAsync(page)).ShouldBe(DarkPage);
        }

        // 4. The client's booking page stays light for a person who chose dark.
        (await page.GotoAsync(root + "/book")).ShouldNotBeNull().Ok.ShouldBeTrue();
        (await page.Locator("html").GetAttributeAsync("data-theme")).ShouldBeNull();
        if (styled)
        {
            (await BackgroundAsync(page)).ShouldBe(LightPage);
        }

        // 5. Back to light.
        (await page.GotoAsync(root + "/admin")).ShouldNotBeNull().Ok.ShouldBeTrue();
        await page.OpenNavAsync("nav-look");
        await page.ReachAsync("**/admin/look");
        await page.GetByRole(AriaRole.Radio, new PageGetByRoleOptions { Name = "Light", Exact = true }).CheckAsync();
        await page.GetByTestId("save-own-look").ClickAsync();
        await Assertions.Expect(page.GetByTestId("flash")).ToHaveTextAsync("Saved. Your back office is light.");
        (await page.Locator("html").GetAttributeAsync("data-theme")).ShouldBeNull();
        await CheckPageAsync(page, styled, 390, "own-look-light-mobile-390.png", LightPage);
    }

    [Theory]
    [InlineData("purple", 390, 844)]
    [InlineData("purple", 1280, 900)]
    [InlineData("charcoal", 390, 844)]
    [InlineData("charcoal", 1280, 900)]
    public async Task The_owners_dark_pages_read_well_in_two_button_colours(string colour, int width, int height)
    {
        var tenantId = await app.EnsureTenantAsync(Slug, "Studio 20", [("Cut & blow-dry", 45, 45m), ("Colour", 90, 80m)]);
        await app.EnsureDemoStaffAsync(tenantId);
        await app.EnsureUserAsync(tenantId, OwnerEmail, "Night Owner", Role.Owner, Password);
        await app.UseDefaultSettingsAsync(tenantId);
        var lastName = "Dusk" + Random.Shared.Next(1000, 9999).ToString(CultureInfo.InvariantCulture);
        // The calendar shows its three depths of a visit: booked, confirmed and arrived (ADR 0092).
        var (arrived, _, _, _) = await app.AddVisitDueNowAsync(tenantId, "Ivy", lastName);
        await app.SetVisitStatusAsync(tenantId, arrived, AppointmentStatus.Arrived);
        var (confirmed, _, _) = await app.AddVisitAsync(tenantId, "Noor", lastName, Duration.FromMinutes(-20), deposit: 0m);
        await app.SetVisitStatusAsync(tenantId, confirmed, AppointmentStatus.Confirmed);
        await app.AddVisitAsync(tenantId, "Ada", lastName, Duration.FromMinutes(-50), deposit: 0m);
        var (_, clientId, _) = await app.AddVisitAsync(tenantId, "Mila", lastName, -Duration.FromDays(2), deposit: 0m, email: "mila@example.com", phoneE164: "+447700900456");
        await app.InTenantAsync(tenantId, async services =>
        {
            var settings = services.GetRequiredService<ISettingService>();
            await settings.SaveAsync(new LookSettings { ButtonColour = colour });
        });

        try
        {
            await app.InTenantAsync(tenantId, async services =>
            {
                var users = services.GetRequiredService<IUserService>();
                var owner = (await users.FindByEmailAsync(OwnerEmail)).ShouldNotBeNull();
                (await services.GetRequiredService<IOwnLookService>().SetAsync(owner.Id, Look.Dark)).ShouldBeTrue();
            });
            await using var context = await app.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = width, Height = height } });
            var page = await context.NewPageAsync();
            var root = app.TenantUrl(Slug);
            (await page.GotoAsync(root + "/account/login")).ShouldNotBeNull().Ok.ShouldBeTrue();
            await page.GetByLabel("Email").FillAsync(OwnerEmail);
            await page.GetByLabel("Password").FillAsync(Password);
            await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Sign in" }).ClickAsync();
            await page.ReachAsync(url => new Uri(url).AbsolutePath == "/admin");
            var styled = await StylesheetLoadedAsync(page);
            (await page.Locator("html").GetAttributeAsync("data-accent")).ShouldBe(colour);

            var pages = new (string Path, string Name)[]
            {
                ("/admin", "dashboard"),
                ("/admin/appointments", "day-list"),
                ("/admin/appointments/calendar", "calendar"),
                ($"/admin/clients/{clientId}", "client-card"),
                ("/admin/payments/cash-up", "till"),
                ("/admin/settings/notifications", "settings"),
                ("/admin/look", "own-look"),
            };
            var label = width < 640 ? "mobile" : "desk";
            foreach (var (path, name) in pages)
            {
                (await page.GotoAsync(root + path)).ShouldNotBeNull().Ok.ShouldBeTrue(path);
                (await page.Locator("html").GetAttributeAsync("data-theme")).ShouldBe("dark", path);
                await CheckPageAsync(page, styled, width, $"own-look-{name}-{colour}-dark-{label}-{width}.png", DarkPage);
            }
        }
        finally
        {
            // The other browser tests share this salon and expect the purple.
            await app.UseDefaultSettingsAsync(tenantId);
        }
    }

    private static async Task SignInAsync(IPage page, string root)
    {
        (await page.GotoAsync(root + "/account/login")).ShouldNotBeNull().Ok.ShouldBeTrue();
        await page.GetByLabel("Email").FillAsync(StaffEmail);
        await page.GetByLabel("Password").FillAsync(Password);
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Sign in" }).ClickAsync();
        await page.ReachAsync(url => new Uri(url).AbsolutePath == "/admin");
    }

    /// <summary>The page's own colour (when styled), no sideways scroll, a full-page screenshot for the PR and an axe pass.</summary>
    private static async Task CheckPageAsync(IPage page, bool styled, int width, string screenshot, string background)
    {
        await page.WaitForFunctionAsync("() => document.readyState === 'complete' && !document.getAnimations().some(a => a.playState === 'running')");
        if (styled)
        {
            (await BackgroundAsync(page)).ShouldBe(background, screenshot);
            (await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth")).ShouldBeLessThanOrEqualTo(width, screenshot);
        }

        await page.ScreenshotAsync(new PageScreenshotOptions
        {
            Path = Path.Combine(KestrelAppFixture.ScreenshotDirectory, screenshot),
            FullPage = true,
        });
        var axe = await page.RunAxe();
        axe.Violations.ShouldBeEmpty(screenshot + ": " + string.Join("; ", axe.Violations.Select(v => $"{v.Id}: {v.Help} ({string.Join(", ", v.Nodes.Take(3).Select(n => n.Html))})")));
    }

    private static Task<string> BackgroundAsync(IPage page)
        => page.EvaluateAsync<string>("() => getComputedStyle(document.documentElement).backgroundColor");

    /// <summary>True when a stylesheet resolved with rules in it (a 404 or an empty body parses to zero rules).</summary>
    private static Task<bool> StylesheetLoadedAsync(IPage page)
        => page.EvaluateAsync<bool>("() => Array.from(document.styleSheets).some(s => s.href && s.cssRules.length > 0)");
}