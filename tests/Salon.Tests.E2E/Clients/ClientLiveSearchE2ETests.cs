using System.Globalization;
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
/// Search as you type on the back office (ADR 0116): the owner types part of a name into the client search without
/// pressing Enter and the list narrows in place, the field keeps the focus, the caret and what was typed, the address
/// follows without a step in the history per pause, and emptying the field brings every client back. On a desk and on
/// a 390 px phone; axe clean and captured for the PR once the list has finished arriving.
/// </summary>
public class ClientLiveSearchE2ETests(KestrelAppFixture app) : IClassFixture<KestrelAppFixture>
{
    // Own slug: test classes share one database and the fixture replaces the salon's rows.
    private const string Slug = "studio-20-live-search";
    private const string Email = "owner@studio-20-live-search.local";
    private const string Password = "Studio20!e2e";

    private static readonly (string First, string Last)[] Clients =
    [
        ("Olivia", "Hart"),
        ("Grace", "Hartley"),
        ("Amelia", "Stone"),
        ("Jack", "Wilson"),
        ("Noah", "Patel"),
    ];

    [Theory]
    [InlineData(1280, 800, "clients-live-search-desktop.png")]
    [InlineData(390, 844, "clients-live-search-mobile-390.png")]
    public async Task The_owner_types_part_of_a_name_and_the_list_narrows_without_Enter(int width, int height, string screenshot)
    {
        var tenantId = await app.EnsureTenantAsync(Slug, "Studio 20", []);
        await app.EnsureUserAsync(tenantId, Email, "Studio 20 Owner", Role.Owner, Password);
        await EnsureClientsAsync(tenantId);
        await using var context = await app.Browser.NewContextAsync(new BrowserNewContextOptions
        {
            ViewportSize = new ViewportSize { Width = width, Height = height },
        });
        var page = await context.NewPageAsync();

        await page.GotoAsync(app.TenantUrl(Slug) + "/admin/clients");
        await page.GetByLabel("Email").FillAsync(Email);
        await page.GetByLabel("Password").FillAsync(Password);
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Sign in" }).ClickAsync();
        await page.ReachAsync("**/admin/clients");
        var styled = await page.EvaluateAsync<bool>("() => Array.from(document.styleSheets).some(s => s.href && s.cssRules.length > 0)");
        (await page.GetByTestId("client-row").CountAsync()).ShouldBe(Clients.Length);
        await page.EvaluateAsync("() => { window.sameDocument = true; }");
        var steps = await page.EvaluateAsync<int>("() => history.length");
        var search = page.GetByRole(AriaRole.Searchbox, new PageGetByRoleOptions { Name = "Search by name or phone number", Exact = true });

        // 1. Part of a name, no Enter: the list narrows in place and the field keeps the focus and the caret.
        await search.ClickAsync();
        await search.PressSequentiallyAsync("hart", new LocatorPressSequentiallyOptions { Delay = 40 });
        await page.ReachAsync("**/admin/clients?q=hart");
        await page.WaitForFunctionAsync("() => document.querySelectorAll('[data-testid=\"client-row\"]').length === 2");
        (await page.GetByTestId("client-row").AllTextContentsAsync()).Select(Name).ShouldBe(["Olivia Hart", "Grace Hartley"]);
        (await FieldAsync(page)).ShouldBe(("q", "hart", 4));
        (await SameDocumentAsync(page)).ShouldBeTrue("typing swapped the list instead of loading the page");
        (await page.EvaluateAsync<int>("() => history.length")).ShouldBe(steps, "the address follows the search without a step per pause");
        await CheckPageAsync(page, styled, width, screenshot);

        // 2. A name nobody has: the list says so, with what was typed.
        await search.PressSequentiallyAsync("zz", new LocatorPressSequentiallyOptions { Delay = 40 });
        await page.ReachAsync("**/admin/clients?q=hartzz");
        (await page.GetByTestId("empty-state").TextContentAsync()).ShouldNotBeNull().Trim().ShouldBe("No clients match “hartzz”.");
        (await FieldAsync(page)).ShouldBe(("q", "hartzz", 6));

        // 3. Emptying the field brings every client back, the focus still in it.
        await search.ClearAsync();
        await page.ReachAsync("**/admin/clients");
        await page.WaitForFunctionAsync($"() => document.querySelectorAll('[data-testid=\"client-row\"]').length === {Clients.Length}");
        (await FieldAsync(page)).ShouldBe(("q", string.Empty, 0));
        (await SameDocumentAsync(page)).ShouldBeTrue();
    }

    /// <summary>The salon's clients are exactly <see cref="Clients"/>, whatever an earlier run left behind.</summary>
    private Task EnsureClientsAsync(Guid tenantId)
        => app.InTenantAsync(tenantId, async services =>
        {
            var db = services.GetRequiredService<SalonDbContext>();
            var existing = await db.Clients.Select(c => c.FirstName + " " + c.LastName).ToListAsync();
            var now = SystemClock.Instance.GetCurrentInstant();
            foreach (var (first, last) in Clients.Where(c => !existing.Contains(c.First + " " + c.Last)))
            {
                db.Clients.Add(new Client { FirstName = first, LastName = last, CreatedAt = now, UpdatedAt = now });
            }

            await db.SaveChangesAsync();
        });

    /// <summary>The client's name from a row's text: the first line, without the inactive badge or the phone.</summary>
    private static string Name(string row) => string.Join(' ', row.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Take(2));

    /// <summary>The focused element's id, the search field's value and where its caret is.</summary>
    private static async Task<(string Id, string Value, int Caret)> FieldAsync(IPage page)
    {
        var field = await page.EvaluateAsync<string[]>("() => [document.activeElement?.id ?? '', document.getElementById('q').value, String(document.getElementById('q').selectionStart)]");
        return (field[0], field[1], int.Parse(field[2], CultureInfo.InvariantCulture));
    }

    private static Task<bool> SameDocumentAsync(IPage page) => page.EvaluateAsync<bool>("() => window.sameDocument === true");

    /// <summary>No sideways scroll (when styled), a screenshot for the PR and an axe pass, after the fade has ended.</summary>
    private static async Task CheckPageAsync(IPage page, bool styled, int width, string screenshot)
    {
        if (styled)
        {
            (await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth")).ShouldBeLessThanOrEqualTo(width);
        }

        await page.WaitForFunctionAsync("() => !document.getAnimations().some(a => a.playState === 'running')");
        await page.ScreenshotAsync(new PageScreenshotOptions
        {
            Path = Path.Combine(KestrelAppFixture.ScreenshotDirectory, screenshot),
            FullPage = true,
        });
        var axe = await page.RunAxe();
        axe.Violations.ShouldBeEmpty(string.Join("; ", axe.Violations.Select(v => $"{v.Id}: {v.Help}")));
    }
}