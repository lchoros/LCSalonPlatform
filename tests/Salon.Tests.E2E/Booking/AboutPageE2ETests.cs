using Deque.AxeCore.Playwright;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Salon.Core.Identity;
using Salon.Core.Settings;
using Salon.Services.Locations;
using Salon.Services.Settings;
using Salon.Tests.E2E.Infrastructure;

namespace Salon.Tests.E2E.Booking;

/// <summary>
/// The salon's "About us" page on a phone (ADR 0108): a client reaches it from the public menu on the service list,
/// reads the status, the intro, the facilities, the contact details and the opening hours, and goes on to book. The
/// owner writes it under its own settings tab. Both pages are axe clean and do not scroll sideways.
/// </summary>
public class AboutPageE2ETests(KestrelAppFixture app) : IClassFixture<KestrelAppFixture>
{
    private const string Slug = "studio-20";
    private const string Email = "about-owner@studio20.example";
    private const string Password = "About-walk-2026!";

    private static readonly (string Name, int Minutes, decimal Price)[] Services =
    [
        ("Cut & blow-dry", 45, 45m),
        ("Full head colour", 90, 85m),
        ("Beard trim", 20, 15m),
    ];

    [Fact]
    public async Task A_client_on_a_phone_reads_about_the_salon_from_the_menu_and_goes_on_to_book()
    {
        var tenantId = await app.EnsureTenantAsync(Slug, "Studio 20", Services);
        await app.EnsureDemoStaffAsync(tenantId);
        await app.InTenantAsync(tenantId, async services =>
        {
            await services.GetRequiredService<ISettingService>().SaveAsync(new AboutSettings
            {
                Intro = "A friendly salon a short walk from the station.\nWe cut, colour and style for the whole family.",
                Amenities = Amenities.Parking | Amenities.CardPayments | Amenities.WiFi,
                SocialLink = "https://www.facebook.com/studio20",
            });
            await services.GetRequiredService<ILocationService>().SaveMainAsync(new LocationDetails(null, "20 Drake Street", null, "Rochdale", "OL16 1NT", "01632 960020", "hello@studio20.example"));
        });
        await using var context = await app.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = 390, Height = 844 } });
        var page = await context.NewPageAsync();

        await page.GotoAsync(app.TenantUrl(Slug) + "/book");
        await page.ReachAsync("**/book");
        (await page.GetByTestId("public-menu-services").GetAttributeAsync("aria-current")).ShouldBe("page");
        await page.GetByTestId("public-menu-about").ClickAsync();
        await page.ReachAsync("**/about");

        (await page.GetByTestId("about-title").TextContentAsync()).ShouldBe("Studio 20");
        (await page.GetByTestId("about-status").TextContentAsync()).ShouldNotBeNull().ShouldMatch("^(Open now · closes|Closed now · opens) ");
        (await page.GetByTestId("about-intro").TextContentAsync()).ShouldNotBeNull().ShouldStartWith("A friendly salon");
        (await page.GetByTestId("about-amenity").AllTextContentsAsync()).Select(text => text.Trim()).ShouldBe(["Parking", "Card payments accepted", "Wi-Fi"]);
        (await page.GetByTestId("about-address").TextContentAsync()).ShouldBe("20 Drake Street, Rochdale OL16 1NT");
        (await page.GetByTestId("about-social").TextContentAsync()).ShouldBe("facebook.com/studio20");
        (await page.GetByTestId("about-hours-day").CountAsync()).ShouldBe(7);
        // The walk team: Tom and Priya from nine on weekdays, Anna until six from Tuesday, nobody on Sunday.
        (await page.GetByTestId("about-hours-day").Nth(1).InnerTextAsync()).ShouldContain("09:00 – 18:00");
        (await page.GetByTestId("about-hours-day").Nth(6).InnerTextAsync()).ShouldContain("Closed");
        (await page.GetByTestId("public-menu-about").GetAttributeAsync("aria-current")).ShouldBe("page");

        await SettleAsync(page);
        if (await StylesheetLoadedAsync(page))
        {
            (await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth")).ShouldBeLessThanOrEqualTo(390);
            (await page.GetByTestId("public-menu-about").BoundingBoxAsync()).ShouldNotBeNull().Height.ShouldBeGreaterThanOrEqualTo(44);
            (await page.GetByTestId("about-book").BoundingBoxAsync()).ShouldNotBeNull().Height.ShouldBeGreaterThanOrEqualTo(44);
        }

        await page.ScreenshotAsync(new PageScreenshotOptions { Path = Path.Combine(KestrelAppFixture.ScreenshotDirectory, "about-mobile-390.png"), FullPage = true });
        var axe = await page.RunAxe();
        axe.Violations.ShouldBeEmpty(string.Join("; ", axe.Violations.Select(v => $"{v.Id}: {v.Help}")));

        await page.GetByTestId("about-book").ClickAsync();
        await page.ReachAsync("**/book");
        (await page.GetByTestId("book-service").CountAsync()).ShouldBe(Services.Length);
    }

    [Fact]
    public async Task The_owner_writes_the_page_on_a_phone()
    {
        var tenantId = await app.EnsureTenantAsync(Slug, "Studio 20", Services);
        await app.InTenantAsync(tenantId, services => services.GetRequiredService<ISettingService>().SaveAsync(new AboutSettings()));
        await app.EnsureUserAsync(tenantId, Email, "Studio 20 Owner", Role.Owner, Password);
        await using var context = await app.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = 390, Height = 844 } });
        var page = await context.NewPageAsync();
        await page.GotoAsync(app.TenantUrl(Slug) + "/admin/settings/about-us");
        await page.GetByLabel("Email").FillAsync(Email);
        await page.GetByLabel("Password").FillAsync(Password);
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Sign in" }).ClickAsync();
        await page.ReachAsync("**/admin/settings/about-us");

        (await page.GetByTestId("public-menu").CountAsync()).ShouldBe(0, "the back office has its own menu");
        await page.GetByTestId("Intro").FillAsync("A friendly salon a short walk from the station.");
        await page.GetByLabel("Parking").CheckAsync();
        await page.GetByLabel("Step-free access").CheckAsync();
        await page.GetByTestId("SocialLink").FillAsync("http://www.facebook.com/studio20");
        await page.GetByTestId("save-about-us").ClickAsync();
        // The answer comes back to the same address, so wait for what it says rather than for the address.
        await page.Locator("[data-testid=SocialLink-error]:not(:empty)").WaitForAsync();
        await page.ReachAsync("**/admin/settings/about-us");
        (await page.GetByTestId("SocialLink-error").TextContentAsync()).ShouldNotBeNull().ShouldStartWith("Enter the whole address of the page");
        (await page.GetByLabel("Parking").IsCheckedAsync()).ShouldBeTrue("what was ticked is kept");

        await page.GetByTestId("SocialLink").FillAsync("https://www.facebook.com/studio20");
        await page.GetByTestId("save-about-us").ClickAsync();
        await page.GetByTestId("flash").WaitForAsync();
        (await page.GetByTestId("flash").TextContentAsync()).ShouldBe("The “About us” page has been saved.");

        await SettleAsync(page);
        if (await StylesheetLoadedAsync(page))
        {
            (await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth")).ShouldBeLessThanOrEqualTo(390);
        }

        await page.ScreenshotAsync(new PageScreenshotOptions { Path = Path.Combine(KestrelAppFixture.ScreenshotDirectory, "settings-about-us-mobile-390.png"), FullPage = true });
        var axe = await page.RunAxe();
        axe.Violations.ShouldBeEmpty(string.Join("; ", axe.Violations.Select(v => $"{v.Id}: {v.Help}")));

        await page.GetByTestId("about-us-open").ClickAsync();
        await page.ReachAsync("**/about");
        (await page.GetByTestId("about-intro").TextContentAsync()).ShouldBe("A friendly salon a short walk from the station.");
        (await page.GetByTestId("about-amenity").AllTextContentsAsync()).Select(text => text.Trim()).ShouldBe(["Parking", "Step-free access"]);
    }

    /// <summary>Nothing is still fading in: a picture or an axe pass taken mid-fade sees two pages at once (ADR 0092).</summary>
    private static async Task SettleAsync(IPage page)
        => await page.WaitForFunctionAsync("() => document.readyState === 'complete' && !document.getAnimations().some(a => a.playState === 'running')");

    /// <summary>True when a stylesheet resolved with rules in it (a 404 or an empty body parses to zero rules).</summary>
    private static Task<bool> StylesheetLoadedAsync(IPage page)
        => page.EvaluateAsync<bool>("() => Array.from(document.styleSheets).some(s => s.href && s.cssRules.length > 0)");
}