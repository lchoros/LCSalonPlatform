using Deque.AxeCore.Playwright;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Salon.Data;
using Salon.Tests.E2E.Infrastructure;

namespace Salon.Tests.E2E.Booking;

/// <summary>
/// The salon's team page on a phone (ADR 0109): a client opens "Staff" from the public menu, reads about the people,
/// taps "Book with Anna", sees only Anna's services with a line that says so, and a service opens the time page with
/// Anna already chosen, past the staff step. Both pages are axe clean and do not scroll sideways.
/// </summary>
public class TeamPageE2ETests(KestrelAppFixture app) : IClassFixture<KestrelAppFixture>
{
    private const string Slug = "studio-20";

    private static readonly (string Name, int Minutes, decimal Price)[] Services =
    [
        ("Cut & blow-dry", 45, 45m),
        ("Full head colour", 90, 85m),
        ("Beard trim", 20, 15m),
    ];

    [Fact]
    public async Task A_client_on_a_phone_picks_a_person_from_the_team_and_reaches_their_times()
    {
        var tenantId = await app.EnsureTenantAsync(Slug, "Studio 20", Services);
        await app.EnsureDemoStaffAsync(tenantId);
        await app.InTenantAsync(tenantId, async services =>
        {
            var db = services.GetRequiredService<SalonDbContext>();
            await db.StaffMembers.Where(s => s.DisplayName == "Anna Kowalska").ExecuteUpdateAsync(s => s
                .SetProperty(p => p.Title, "Colourist")
                .SetProperty(p => p.Bio, "Ten years of colour.\nAsk me about a bold balayage."));
        });
        await using var context = await app.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = 390, Height = 844 } });
        var page = await context.NewPageAsync();

        await page.GotoAsync(app.TenantUrl(Slug) + "/book");
        await page.ReachAsync("**/book");
        await page.GetByTestId("public-menu-team").ClickAsync();
        await page.ReachAsync("**/team");

        (await page.GetByTestId("public-menu-team").GetAttributeAsync("aria-current")).ShouldBe("page");
        (await page.GetByTestId("team-name").AllTextContentsAsync()).ShouldBe(["Anna Kowalska", "Tom Reed", "Priya Shah"]);
        (await page.GetByTestId("team-role").First.TextContentAsync()).ShouldBe("Colourist");
        (await page.GetByTestId("team-bio").First.InnerTextAsync()).ShouldStartWith("Ten years of colour.");
        await CheckAsync(page, "team-mobile-390.png");

        await page.GetByRole(AriaRole.Link, new PageGetByRoleOptions { Name = "Book with Anna" }).ClickAsync();
        await page.ReachAsync(url => url.Contains("/book?staff=", StringComparison.Ordinal));
        (await page.GetByTestId("booking-with").InnerTextAsync()).ShouldStartWith("Booking with Anna");
        (await page.GetByTestId("book-service").CountAsync()).ShouldBe(Services.Length, "Anna does all three in the demo salon");
        await CheckAsync(page, "book-with-anna-mobile-390.png");

        await page.GetByTestId("book-service").First.ClickAsync();
        await page.ReachAsync(url => url.Contains("/book/", StringComparison.Ordinal) && !url.Contains("/staff", StringComparison.Ordinal) && url.Contains("staff=", StringComparison.Ordinal));
        (await page.GetByTestId("summary-staff").First.TextContentAsync()).ShouldNotBeNull().Trim().ShouldBe("Anna Kowalska");
        await CheckAsync(page, "book-with-anna-times-mobile-390.png");

        // "show all" takes the person off again.
        await page.GoBackAsync();
        await page.ReachAsync(url => url.Contains("/book?staff=", StringComparison.Ordinal));
        await page.GetByTestId("booking-with-clear").ClickAsync();
        await page.ReachAsync("**/book");
        (await page.GetByTestId("booking-with").CountAsync()).ShouldBe(0);
    }

    private static async Task CheckAsync(IPage page, string screenshot)
    {
        await SettleAsync(page);
        if (await StylesheetLoadedAsync(page))
        {
            (await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth")).ShouldBeLessThanOrEqualTo(390);
        }

        await page.ScreenshotAsync(new PageScreenshotOptions { Path = Path.Combine(KestrelAppFixture.ScreenshotDirectory, screenshot), FullPage = true });
        var axe = await page.RunAxe();
        axe.Violations.ShouldBeEmpty(string.Join("; ", axe.Violations.Select(v => $"{v.Id}: {v.Help}")));
    }

    /// <summary>Nothing is still fading in: a picture or an axe pass taken mid-fade sees two pages at once (ADR 0092).</summary>
    private static async Task SettleAsync(IPage page)
        => await page.WaitForFunctionAsync("() => document.readyState === 'complete' && !document.getAnimations().some(a => a.playState === 'running')");

    /// <summary>True when a stylesheet resolved with rules in it (a 404 or an empty body parses to zero rules).</summary>
    private static Task<bool> StylesheetLoadedAsync(IPage page)
        => page.EvaluateAsync<bool>("() => Array.from(document.styleSheets).some(s => s.href && s.cssRules.length > 0)");
}