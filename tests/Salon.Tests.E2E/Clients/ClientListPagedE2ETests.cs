using Deque.AxeCore.Playwright;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using NodaTime;
using Salon.Core.Clients;
using Salon.Core.Identity;
using Salon.Data;
using Salon.Tests.E2E.Infrastructure;

namespace Salon.Tests.E2E.Clients;

/// <summary>
/// The client list in pages (ADR 0124) on a 390 px phone: a salon with 45 clients opens on the first twenty with the
/// total, the owner goes to the next page, then types a search and the list and the pager follow in place (ADR 0116):
/// back to the first page of what matches, and no pager once it fits on one. Axe clean and captured for the PR.
/// </summary>
public class ClientListPagedE2ETests(KestrelAppFixture app) : IClassFixture<KestrelAppFixture>
{
    // Own slug: test classes share one database and the fixture replaces the salon's rows.
    private const string Slug = "studio-20-client-pages";
    private const string Email = "owner@studio-20-client-pages.local";
    private const string Password = "Studio20!e2e";
    private const string Screenshot = "clients-list-paged-mobile-390.png";
    private const int Width = 390;

    /// <summary>25 Browns and 20 Smiths: three pages of twenty.</summary>
    private static readonly string[] LastNames =
        [.. Enumerable.Range(1, 25).Select(i => $"Brown{i:00}"), .. Enumerable.Range(1, 20).Select(i => $"Smith{i:00}")];

    [Fact]
    public async Task The_owner_pages_through_the_clients_and_a_search_brings_the_pager_along()
    {
        var tenantId = await app.EnsureTenantAsync(Slug, "Studio 20", []);
        await app.EnsureUserAsync(tenantId, Email, "Studio 20 Owner", Role.Owner, Password);
        await EnsureClientsAsync(tenantId);
        await using var context = await app.Browser.NewContextAsync(new BrowserNewContextOptions
        {
            ViewportSize = new ViewportSize { Width = Width, Height = 844 },
        });
        var page = await context.NewPageAsync();

        await page.GotoAsync(app.TenantUrl(Slug) + "/admin/clients");
        await page.GetByLabel("Email").FillAsync(Email);
        await page.GetByLabel("Password").FillAsync(Password);
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Sign in" }).ClickAsync();
        await page.ReachAsync("**/admin/clients");
        var styled = await page.EvaluateAsync<bool>("() => Array.from(document.styleSheets).some(s => s.href && s.cssRules.length > 0)");
        var pages = page.GetByRole(AriaRole.Navigation, new PageGetByRoleOptions { Name = "Pages" });

        // 1. The first twenty, A–Z, and the total.
        (await RowNamesAsync(page)).ShouldBe(Expected(0, 20));
        (await pages.GetByTestId("pager-summary").TextContentAsync()).ShouldBe("1 to 20 of 45");
        (await page.GetByRole(AriaRole.Link, new PageGetByRoleOptions { Name = "A–Z" }).GetAttributeAsync("aria-current")).ShouldBe("true");
        (await page.GetByText("Last visit: —").CountAsync()).ShouldBe(20, "nobody here has been yet");
        await page.EvaluateAsync("() => { window.sameDocument = true; }");

        // 2. The next page continues where the first stopped.
        await pages.GetByRole(AriaRole.Link, new LocatorGetByRoleOptions { Name = "Next" }).ClickAsync();
        await page.ReachAsync("**/admin/clients?page=2");
        await page.WaitForFunctionAsync("() => document.querySelector('[data-testid=\"pager-summary\"]')?.textContent === '21 to 40 of 45'");
        (await RowNamesAsync(page)).ShouldBe(Expected(20, 20));
        (await SameDocumentAsync(page)).ShouldBeTrue("the page swapped in place");

        // 3. A search starts again at its own first page, with its own total.
        var search = page.GetByRole(AriaRole.Searchbox, new PageGetByRoleOptions { Name = "Search by name or phone number", Exact = true });
        await search.ClickAsync();
        await search.PressSequentiallyAsync("brown", new LocatorPressSequentiallyOptions { Delay = 40 });
        await page.ReachAsync("**/admin/clients?q=brown");
        await page.WaitForFunctionAsync("() => document.querySelector('[data-testid=\"pager-summary\"]')?.textContent === '1 to 20 of 25'");
        (await RowNamesAsync(page)).ShouldBe(Expected(0, 20));
        (await page.EvaluateAsync<string>("() => document.activeElement?.id ?? ''")).ShouldBe("q", "the field keeps the focus");
        (await SameDocumentAsync(page)).ShouldBeTrue();
        await CheckPageAsync(page, styled);

        // 4. Narrower: one page, so no pager.
        await search.PressSequentiallyAsync("0", new LocatorPressSequentiallyOptions { Delay = 40 });
        await page.ReachAsync("**/admin/clients?q=brown0");
        await page.WaitForFunctionAsync("() => document.querySelectorAll('[data-testid=\"client-row\"]').length === 9");
        (await page.GetByTestId("pager").CountAsync()).ShouldBe(0);
        (await RowNamesAsync(page)).ShouldBe(Expected(0, 9));
        (await SameDocumentAsync(page)).ShouldBeTrue();
    }

    private static string[] Expected(int skip, int take) => [.. LastNames.Skip(skip).Take(take).Select(l => "Ann " + l)];

    /// <summary>The salon's clients are exactly <see cref="LastNames"/>, whatever an earlier run left behind.</summary>
    private Task EnsureClientsAsync(Guid tenantId)
        => app.InTenantAsync(tenantId, async services =>
        {
            var db = services.GetRequiredService<SalonDbContext>();
            var existing = await db.Clients.Select(c => c.LastName).ToListAsync();
            var now = SystemClock.Instance.GetCurrentInstant();
            foreach (var last in LastNames.Where(l => !existing.Contains(l)))
            {
                db.Clients.Add(new Client { FirstName = "Ann", LastName = last, CreatedAt = now, UpdatedAt = now });
            }

            await db.SaveChangesAsync();
        });

    private static async Task<string[]> RowNamesAsync(IPage page)
        => [.. (await page.GetByTestId("client-name").AllTextContentsAsync()).Select(n => n.Trim())];

    private static Task<bool> SameDocumentAsync(IPage page) => page.EvaluateAsync<bool>("() => window.sameDocument === true");

    /// <summary>No sideways scroll (when styled), a screenshot for the PR and an axe pass, after the fade has ended.</summary>
    private static async Task CheckPageAsync(IPage page, bool styled)
    {
        if (styled)
        {
            (await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth")).ShouldBeLessThanOrEqualTo(Width);
        }

        await page.WaitForFunctionAsync("() => !document.getAnimations().some(a => a.playState === 'running')");
        await page.ScreenshotAsync(new PageScreenshotOptions
        {
            Path = Path.Combine(KestrelAppFixture.ScreenshotDirectory, Screenshot),
            FullPage = true,
        });
        var axe = await page.RunAxe();
        axe.Violations.ShouldBeEmpty(string.Join("; ", axe.Violations.Select(v => $"{v.Id}: {v.Help}")));
    }
}
