using Deque.AxeCore.Playwright;
using Microsoft.Playwright;
using Salon.Core.Identity;
using Salon.Tests.E2E.Infrastructure;

namespace Salon.Tests.E2E.Help;

/// <summary>
/// No dead ends for a Staff login on a phone (ADR 0084, follow-up 2026-12-09): the guide explains every job but offers
/// the way only onto pages this login opens, no link on the page ends on the refusal, and the "Salon admin" button on
/// the password page brings the person back to the dashboard. Axe clean at 390 px.
/// </summary>
public class GuideForStaffE2ETests(KestrelAppFixture app) : IClassFixture<KestrelAppFixture>
{
    private const string Slug = "studio-20";
    private const string Email = "guide-staff@studio20.example";
    private const string Name = "Sam Stylist";
    private const string Password = "Staff-walk-2026!";

    [Fact]
    public async Task A_staff_login_reads_the_guide_without_a_way_onto_a_refusal_and_comes_back_to_the_dashboard()
    {
        var tenantId = await app.EnsureTenantAsync(Slug, "Studio 20", [("Cut & blow-dry", 45, 45m)]);
        await app.EnsureUserAsync(tenantId, Email, Name, Role.Staff, Password);
        await using var context = await app.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = 390, Height = 844 } });
        var page = await context.NewPageAsync();

        await page.GotoAsync(app.TenantUrl(Slug) + "/admin");
        await page.GetByLabel("Email").FillAsync(Email);
        await page.GetByLabel("Password").FillAsync(Password);
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Sign in" }).ClickAsync();
        await page.ReachAsync("**/admin");

        // 1. The guide, from the foot of the menu (on a phone the menu is a drawer, ADR 0080).
        await OpenMenuAsync(page);
        await page.GetByRole(AriaRole.Link, new PageGetByRoleOptions { Name = "Guide", Exact = true }).ClickAsync();
        await page.ReachAsync("**/admin/guide");

        // Every job is still explained; the way there is offered only for the booking page, which anybody opens.
        var open = page.GetByRole(AriaRole.Link, new PageGetByRoleOptions { Name = "Open this page" });
        (await open.CountAsync()).ShouldBe(1);
        (await open.GetAttributeAsync("href")).ShouldBe("/book");
        (await page.GetByText("Not part of your login: the salon's owner or manager looks after this.").CountAsync()).ShouldBe(4);
        (await page.GetByRole(AriaRole.Heading, new PageGetByRoleOptions { Level = 2 }).CountAsync()).ShouldBe(5);

        // No link on the page, the menu and the bottom bar among them, ends on the refusal.
        var dead = await page.EvaluateAsync<string[]>(
            "async () => (await Promise.all([...new Set([...document.querySelectorAll('a[href^=\"/\"]')].map(a => a.getAttribute('href')).filter(h => !h.startsWith('/img/')))]"
            + ".map(async href => { const answer = await fetch(href); return answer.ok && !new URL(answer.url).pathname.startsWith('/account/denied') ? null : href + ' ' + answer.status; }))).filter(x => x)");
        dead.ShouldBeEmpty(string.Join("; ", dead));

        if (await page.EvaluateAsync<bool>("() => Array.from(document.styleSheets).some(s => s.href && s.cssRules.length > 0)"))
        {
            (await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth")).ShouldBeLessThanOrEqualTo(390);
        }

        await page.ScreenshotAsync(new PageScreenshotOptions { Path = Path.Combine(KestrelAppFixture.ScreenshotDirectory, "guide-staff-login-mobile-390.png"), FullPage = true });
        var axe = await page.RunAxe();
        axe.Violations.ShouldBeEmpty(string.Join("; ", axe.Violations.Select(v => $"{v.Id}: {v.Help}")));

        // 2. Their own name opens their password page, outside the back office; "Salon admin" brings them back.
        await OpenMenuAsync(page);
        await page.GetByRole(AriaRole.Link, new PageGetByRoleOptions { Name = Name, Exact = true }).ClickAsync();
        await page.ReachAsync("**/account/password");
        await page.GetByRole(AriaRole.Link, new PageGetByRoleOptions { Name = "Salon admin", Exact = true }).ClickAsync();
        await page.ReachAsync("**/admin");
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new PageGetByRoleOptions { Name = "Today", Level = 1 })).ToBeVisibleAsync();
    }

    /// <summary>On a phone the menu lives behind the hamburger; on a desk it is simply there.</summary>
    private static async Task OpenMenuAsync(IPage page)
    {
        var hamburger = page.Locator("label[for=nav-drawer]").Filter(new LocatorFilterOptions { HasText = "Menu" }).First;
        if (await hamburger.IsVisibleAsync())
        {
            await hamburger.ClickAsync();
        }
    }
}