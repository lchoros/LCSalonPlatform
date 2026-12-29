using Deque.AxeCore.Playwright;
using Microsoft.Playwright;
using NodaTime;
using NodaTime.Text;
using Salon.Core.Identity;
using Salon.Core.Settings;
using Salon.Tests.E2E.Infrastructure;

namespace Salon.Tests.E2E.Appointments;

/// <summary>
/// ADR 0171: the owner lets clients book ninety days ahead; the desk books a visit almost a year ahead, moves it to another
/// day there, and is told in plain words when a day is too far. Axe clean, no sideways scroll.
/// </summary>
public class HowFarAheadE2ETests(KestrelAppFixture app) : IClassFixture<KestrelAppFixture>
{
    private const string Slug = "studio-20";
    private const string Email = "owner@studio-20.local";
    private const string Password = "Studio20!e2e";

    [Theory]
    [InlineData("mobile", 390, 844)]
    [InlineData("desktop", 1280, 800)]
    public async Task The_owner_sets_the_days_for_clients_and_the_desk_books_almost_a_year_ahead(string label, int width, int height)
    {
        await app.ClearBookingDataAsync(Slug);
        var tenantId = await app.EnsureTenantAsync(Slug, "Studio 20", [("Cut & blow-dry", 45, 45m)]);
        await app.EnsureDemoStaffAsync(tenantId);
        await app.EnsureUserAsync(tenantId, Email, "Studio 20 Owner", Role.Owner, Password);
        await app.UseDefaultSettingsAsync(tenantId);
        var (visitId, clientId, _) = await app.AddVisitAsync(tenantId, "Ivy", "Ahead", Duration.FromDays(4), deposit: 0m);
        var lastDay = BookingSettings.LastDeskDay(SystemClock.Instance.GetCurrentInstant().InZone(DateTimeZoneProviders.Tzdb["Europe/London"]).Date);
        try
        {
            await using var context = await app.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = width, Height = height } });
            var page = await context.NewPageAsync();
            await page.GotoAsync(app.TenantUrl(Slug) + "/admin/settings/start-times");
            await page.GetByLabel("Email").FillAsync(Email);
            await page.GetByLabel("Password").FillAsync(Password);
            await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Sign in" }).ClickAsync();
            await page.ReachAsync("**/admin/settings/start-times");

            // 1. More than the desk itself may is refused beside the field; ninety days are saved.
            var days = page.GetByLabel("How many days ahead clients can book online");
            await Assertions.Expect(days).ToHaveValueAsync("60");
            await days.FillAsync("400");
            await page.GetByTestId("save-start-times").ClickAsync();
            await Assertions.Expect(page.GetByTestId("MaxAdvanceDays-error")).ToHaveTextAsync("Days must be between 1 and 365.");
            await CaptureAsync(page, $"how-far-ahead-settings-error-{label}-{width}.png", width);
            await days.FillAsync("90");
            await page.GetByTestId("save-start-times").ClickAsync();
            await Assertions.Expect(page.GetByTestId("flash")).ToBeVisibleAsync();
            await Assertions.Expect(days).ToHaveValueAsync("90");
            await CaptureAsync(page, $"how-far-ahead-settings-{label}-{width}.png", width);

            // 2. The booking form: a day too far says so; the last open day has times and one is booked.
            var serviceId = await ServiceIdAsync(page, $"{app.TenantUrl(Slug)}/admin/appointments/new?clientId={clientId}");
            string Form(LocalDate day) => $"{app.TenantUrl(Slug)}/admin/appointments/new?clientId={clientId}&serviceId={serviceId}&date={Iso(day)}";
            await page.GotoAsync(Form(lastDay.PlusDays(1)));
            await Assertions.Expect(page.GetByTestId("too-far")).ToContainTextAsync("You can book up to a year ahead, until ");
            await CaptureAsync(page, $"how-far-ahead-book-too-far-{label}-{width}.png", width);
            var slots = page.GetByTestId("slot");
            var open = lastDay;
            await page.GotoAsync(Form(open));
            while (await slots.CountAsync() == 0 && open > lastDay.PlusDays(-7))
            {
                open = open.PlusDays(-1);
                await page.GotoAsync(Form(open));
            }

            await CaptureAsync(page, $"how-far-ahead-book-{label}-{width}.png", width);
            await slots.First.ClickAsync();
            await page.ReachAsync($"**/admin/appointments?date={Iso(open)}");
            await Assertions.Expect(page.GetByTestId("flash")).ToContainTextAsync("Ivy Ahead");

            // 3. The visit's card moves the other visit there too, and says when the day is too far.
            var card = $"{app.TenantUrl(Slug)}/admin/appointments/calendar/{visitId}";
            await page.GotoAsync($"{card}?date={Iso(lastDay.PlusDays(1))}");
            await Assertions.Expect(page.GetByTestId("move-no-slots")).ToContainTextAsync("You can book up to a year ahead, until ");
            await CaptureAsync(page, $"how-far-ahead-card-too-far-{label}-{width}.png", width);
            await page.GetByTestId("move-date").FillAsync(Iso(open));
            await page.ReachAsync($"**/admin/appointments/calendar/{visitId}?*date={Iso(open)}*");
            await page.GetByTestId("move-slot").Last.ClickAsync();
            await page.GetByTestId("move-confirm").ClickAsync();
            await page.ReachAsync($"**/admin/appointments/calendar?view=day&date={Iso(open)}*");
            await Assertions.Expect(page.GetByTestId("flash")).ToContainTextAsync("Ivy Ahead");
            await CaptureAsync(page, $"how-far-ahead-diary-{label}-{width}.png", width);
        }
        finally
        {
            await app.UseDefaultSettingsAsync(tenantId);
            await app.ClearBookingDataAsync(Slug);
        }
    }

    private static string Iso(LocalDate day) => LocalDatePattern.Iso.Format(day);

    private static async Task<string> ServiceIdAsync(IPage page, string address)
    {
        await page.GotoAsync(address);
        return (await page.GetByTestId("service-select").Locator("option").Nth(1).GetAttributeAsync("value")).ShouldNotBeNull();
    }

    private static async Task CaptureAsync(IPage page, string fileName, int width)
    {
        await page.WaitForFunctionAsync("() => !document.getAnimations().some(a => a.playState === 'running')");
        if (await page.EvaluateAsync<bool>("() => Array.from(document.styleSheets).some(s => s.href && s.cssRules.length > 0)"))
        {
            (await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth")).ShouldBeLessThanOrEqualTo(width, fileName);
        }

        // As tall as the page, so the bar at the bottom of a phone covers nothing in the picture.
        var height = page.ViewportSize!.Height;
        await page.SetViewportSizeAsync(width, Math.Max(height, await page.EvaluateAsync<int>("() => document.documentElement.scrollHeight")));
        await page.ScreenshotAsync(new PageScreenshotOptions { Path = Path.Combine(KestrelAppFixture.ScreenshotDirectory, fileName), FullPage = true });
        await page.SetViewportSizeAsync(width, height);
        var axe = await page.RunAxe();
        axe.Violations.ShouldBeEmpty(fileName + ": " + string.Join("; ", axe.Violations.Select(v => $"{v.Id}: {v.Help}")));
    }
}