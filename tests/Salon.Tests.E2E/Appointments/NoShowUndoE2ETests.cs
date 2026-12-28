using System.Globalization;
using Deque.AxeCore.Playwright;
using Microsoft.Playwright;
using Salon.Core.Identity;
using Salon.Tests.E2E.Infrastructure;

namespace Salon.Tests.E2E.Appointments;

/// <summary>
/// The demo owner on a phone marks a visit as a no-show by mistake: the button only asks, a second press closes the
/// question, the answer marks the visit, and the same day list puts it back (ADR 0161). 390 px, axe clean, no
/// horizontal scroll.
/// </summary>
public class NoShowUndoE2ETests(KestrelAppFixture app) : IClassFixture<KestrelAppFixture>
{
    private const string Slug = "studio-20";
    private const string Email = "owner@studio-20.local";
    private const string Password = "Studio20!e2e";

    [Fact]
    public async Task The_demo_owner_is_asked_before_a_no_show_and_puts_a_mistake_right_on_a_phone()
    {
        var tenantId = await app.EnsureTenantAsync(Slug, "Studio 20", [("Cut & blow-dry", 45, 45m)]);
        await app.EnsureDemoStaffAsync(tenantId);
        await app.EnsureUserAsync(tenantId, Email, "Studio 20 Owner", Role.Owner, Password);
        await app.UseDefaultSettingsAsync(tenantId);
        // A surname no earlier run can have left behind, so the visit found below is this run's.
        var client = "Late" + Random.Shared.Next(1000, 9999).ToString(CultureInfo.InvariantCulture);
        var (appointmentId, _, _, _) = await app.AddVisitDueNowAsync(tenantId, "Lena", client);
        await using var context = await app.Browser.NewContextAsync(new BrowserNewContextOptions
        {
            ViewportSize = new ViewportSize { Width = 390, Height = 844 },
        });
        var page = await context.NewPageAsync();

        await page.GotoAsync($"{app.TenantUrl(Slug)}/admin/appointments/calendar/{appointmentId}");
        await page.GetByLabel("Email").FillAsync(Email);
        await page.GetByLabel("Password").FillAsync(Password);
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Sign in" }).ClickAsync();
        await page.ReachAsync($"**/admin/appointments/calendar/{appointmentId}");
        var styled = await StylesheetLoadedAsync(page);

        // 1. The button only opens the question, and closes it again.
        var question = page.GetByTestId("confirm-no-show");
        var yes = question.GetByTestId("no-show-yes");
        (await yes.IsVisibleAsync()).ShouldBeFalse();
        await question.Locator("summary").ClickAsync();
        await Assertions.Expect(yes).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByTestId("no-show-question")).ToContainTextAsync("You can undo this until the end of today.");
        await CheckPageAsync(page, styled, "no-show-yes", "no-show-question-card-mobile-390.png");
        await question.Locator("summary").ClickAsync();
        await Assertions.Expect(yes).ToBeHiddenAsync();

        // 2. Marked: back on the visit's day, which still shows it with a way back.
        await question.Locator("summary").ClickAsync();
        await yes.ClickAsync();
        await page.ReachAsync("**/admin/appointments?date=*");
        var missed = page.GetByTestId("no-show-visit").Filter(new LocatorFilterOptions { HasText = client });
        await Assertions.Expect(missed).ToHaveCountAsync(1);
        await missed.GetByTestId("confirm-undo-no-show").Locator("summary").ClickAsync();
        await Assertions.Expect(missed.GetByTestId("action-undo-no-show")).ToContainTextAsync("Undo this no-show? The visit is marked Booked again.");
        await CheckPageAsync(page, styled, "undo-no-show-yes", "no-show-undo-day-mobile-390.png");

        // 3. Undone: an ordinary visit again, with the same question on the day list.
        await missed.GetByTestId("undo-no-show-yes").ClickAsync();
        await Assertions.Expect(page.GetByTestId("flash")).ToHaveTextAsync("The no-show is undone. The visit is marked Booked again.");
        await Assertions.Expect(missed).ToHaveCountAsync(0);
        var visit = page.GetByTestId("appointment").Filter(new LocatorFilterOptions { HasText = client });
        await visit.GetByTestId("confirm-no-show").Locator("summary").ClickAsync();
        await Assertions.Expect(visit.GetByTestId("no-show-yes")).ToBeVisibleAsync();
        await CheckPageAsync(page, styled, null, "no-show-question-day-mobile-390.png");
    }

    /// <summary>Touch target (when styled), no sideways scroll, a screenshot for the PR and an axe pass.</summary>
    private static async Task CheckPageAsync(IPage page, bool styled, string? targetTestId, string screenshot)
    {
        if (styled)
        {
            if (targetTestId is not null)
            {
                var target = page.GetByTestId(targetTestId).Filter(new LocatorFilterOptions { Visible = true });
                (await target.BoundingBoxAsync()).ShouldNotBeNull().Height.ShouldBeGreaterThanOrEqualTo(44);
            }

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

    /// <summary>True when a stylesheet resolved with rules in it (a 404 or an empty body parses to zero rules).</summary>
    private static Task<bool> StylesheetLoadedAsync(IPage page)
        => page.EvaluateAsync<bool>("() => Array.from(document.styleSheets).some(s => s.href && s.cssRules.length > 0)");
}