using System.Globalization;
using Deque.AxeCore.Playwright;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using NodaTime;
using NodaTime.Text;
using Salon.Core.Identity;
using Salon.Data;
using Salon.Tests.E2E.Infrastructure;

namespace Salon.Tests.E2E.Appointments;

/// <summary>
/// The owner lets a kept time go from the calendar itself on a phone (ADR 0126). On one person's day the kept time is a
/// small block; a tap opens its card, whose button only asks the question; "Yes, let it go" brings the same day of the
/// same person back, with a confirmation and without the block. The question is captured for the PR, passes axe, has
/// a 44 px button and never makes the page scroll sideways at 390 px.
/// </summary>
public class CalendarReleaseKeptE2ETests(KestrelAppFixture app) : IClassFixture<KestrelAppFixture>
{
    private const string Slug = "studio-20";
    private const string Email = "owner@studio-20.local";
    private const string Password = "Studio20!e2e";

    [Fact]
    public async Task The_owner_lets_a_kept_time_go_from_the_calendar_after_saying_yes_on_a_phone()
    {
        var tenantId = await app.EnsureTenantAsync(Slug, "Studio 20", [("Cut & blow-dry", 45, 45m)]);
        await app.EnsureDemoStaffAsync(tenantId);
        await app.EnsureUserAsync(tenantId, Email, "Studio 20 Owner", Role.Owner, Password);
        await app.UseDefaultSettingsAsync(tenantId);
        var lastName = "Kept" + Random.Shared.Next(1000, 9999).ToString(CultureInfo.InvariantCulture);

        try
        {
            var (_, start, _) = await app.KeepFreedTimeAsync(tenantId, "Willa", lastName, "+447700900157");
            var day = LocalDatePattern.Iso.Format(start.InZone(DateTimeZoneProviders.Tzdb["Europe/London"]).Date);
            var staffId = await KeptForAsync(tenantId);
            var calendar = $"/admin/appointments/calendar?view=day&date={day}&staff={staffId}";

            // 1. One person's day on a phone: the kept time is a block on the grid.
            await using var context = await app.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = 390, Height = 844 } });
            var page = await context.NewPageAsync();
            (await page.GotoAsync(app.TenantUrl(Slug) + calendar)).ShouldNotBeNull().Ok.ShouldBeTrue();
            await page.GetByLabel("Email").FillAsync(Email);
            await page.GetByLabel("Password").FillAsync(Password);
            await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Sign in" }).ClickAsync();
            await page.ReachAsync($"**{calendar}");
            var styled = await page.EvaluateAsync<bool>("() => Array.from(document.styleSheets).some(s => s.href && s.cssRules.length > 0)");
            var block = page.GetByTestId("calendar-kept");
            await Assertions.Expect(block).ToHaveCountAsync(1);
            await Assertions.Expect(block).ToContainTextAsync("Kept for Willa");

            // 2. A tap opens its card; the button only asks.
            await block.ClickAsync();
            await page.ReachAsync("**/admin/appointments/calendar/kept/*");
            await Assertions.Expect(page.GetByRole(AriaRole.Heading, new PageGetByRoleOptions { Name = "Kept time", Level = 1 })).ToBeVisibleAsync();
            var ask = page.Locator("summary", new PageLocatorOptions { HasText = "Let this time go" });
            var yes = page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Yes, let it go" });
            await Assertions.Expect(yes).ToBeHiddenAsync();
            await ask.ClickAsync();
            await Assertions.Expect(page.GetByText($"Let this time go? It is no longer kept for Willa {lastName}: anybody can book it, here or online.")).ToBeVisibleAsync();
            await Assertions.Expect(yes).ToBeVisibleAsync();
            if (styled)
            {
                (await ask.BoundingBoxAsync()).ShouldNotBeNull().Height.ShouldBeGreaterThanOrEqualTo(44);
                (await yes.BoundingBoxAsync()).ShouldNotBeNull().Height.ShouldBeGreaterThanOrEqualTo(44);
                var panel = (await page.GetByTestId("release-kept-form").BoundingBoxAsync()).ShouldNotBeNull();
                (panel.X + panel.Width).ShouldBeLessThanOrEqualTo(390, "the question fits the phone's width");
                (await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth")).ShouldBeLessThanOrEqualTo(390);
            }

            await page.ScreenshotAsync(new PageScreenshotOptions
            {
                Path = Path.Combine(KestrelAppFixture.ScreenshotDirectory, "calendar-release-kept-mobile-390.png"),
                FullPage = true,
            });
            var axe = await page.RunAxe();
            axe.Violations.ShouldBeEmpty(string.Join("; ", axe.Violations.Select(v => $"{v.Id}: {v.Help}")));

            // 3. Yes: the same day of the same person, said so, and without the block.
            await yes.ClickAsync();
            await page.ReachAsync($"**{calendar}");
            await Assertions.Expect(page.GetByTestId("flash")).ToHaveTextAsync("The time is no longer kept. Anybody can book it now.");
            (await page.GetByTestId("calendar-kept").CountAsync()).ShouldBe(0);
        }
        finally
        {
            // The other browser tests share this salon and expect the text to waiting clients to be off.
            await app.UseDefaultSettingsAsync(tenantId);
        }
    }

    /// <summary>The person the freed time was kept with: the first bookable person, as the fixture picks them.</summary>
    private async Task<Guid> KeptForAsync(Guid tenantId)
    {
        var staffId = Guid.Empty;
        await app.InTenantAsync(tenantId, async services =>
        {
            var db = services.GetRequiredService<SalonDbContext>();
            staffId = await db.WaitlistOffers.AsNoTracking().Where(o => o.EndedAt == null).OrderByDescending(o => o.OfferedAt).Select(o => o.StaffMemberId).FirstAsync();
        });
        return staffId;
    }
}