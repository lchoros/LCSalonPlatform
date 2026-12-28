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
/// ADR 0167 at the desk: a visit of a service that was retired, with a person who takes no more bookings, is moved from its
/// card to somebody else. The form does not name the person who has gone.
/// </summary>
public class MoveSwitchedOffVisitE2ETests(KestrelAppFixture app) : IClassFixture<KestrelAppFixture>
{
    private const string Slug = "studio-20";
    private const string Email = "owner@studio-20.local";
    private const string Password = "Studio20!e2e";

    [Theory]
    [InlineData("mobile", 390, 844)]
    [InlineData("desktop", 1280, 800)]
    public async Task The_desk_moves_a_visit_whose_service_and_person_are_no_longer_booked(string label, int width, int height)
    {
        await app.ClearBookingDataAsync(Slug);
        var tenantId = await app.EnsureTenantAsync(Slug, "Studio 20", [("Cut & blow-dry", 45, 45m), ("Colour (roots)", 90, 65m)]);
        await app.EnsureDemoStaffAsync(tenantId);
        await app.EnsureUserAsync(tenantId, Email, "Studio 20 Owner", Role.Owner, Password);
        var (appointmentId, _, _) = await app.AddVisitAsync(tenantId, "Ivy", "Stays", Duration.FromDays(4), deposit: 0m);
        await SwitchAsync(tenantId, appointmentId, on: false);
        try
        {
            await using var context = await app.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = width, Height = height } });
            var page = await context.NewPageAsync();
            await page.GotoAsync($"{app.TenantUrl(Slug)}/admin/appointments/calendar/{appointmentId}");
            await page.GetByLabel("Email").FillAsync(Email);
            await page.GetByLabel("Password").FillAsync(Password);
            await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Sign in" }).ClickAsync();
            await page.ReachAsync($"**/admin/appointments/calendar/{appointmentId}");
            var gone = (await page.GetByTestId("card-staff").TextContentAsync()).ShouldNotBeNull().Trim();
            (await page.GetByTestId("move-staff").TextContentAsync()).ShouldNotBeNull().ShouldNotContain(gone);

            // The day of the visit may be a day off for the others: the next days are not.
            var slots = page.GetByTestId("move-slot");
            for (var ahead = 5; ahead <= 11 && await slots.CountAsync() < 4; ahead++)
            {
                var day = LocalDatePattern.Iso.Format(SystemClock.Instance.GetCurrentInstant().InZone(DateTimeZoneProviders.Tzdb["Europe/London"]).Date.PlusDays(ahead));
                await page.GetByTestId("move-date").FillAsync(day);
                await page.ReachAsync($"**/admin/appointments/calendar/{appointmentId}?*date={day}*");
            }

            var time = (await slots.Nth(3).TextContentAsync()).ShouldNotBeNull().Trim();
            await slots.Nth(3).ClickAsync();
            await Assertions.Expect(page.GetByTestId("move-confirm")).ToBeVisibleAsync();
            await page.WaitForFunctionAsync("() => !document.getAnimations().some(a => a.playState === 'running')");
            await page.ScreenshotAsync(new PageScreenshotOptions { Path = Path.Combine(KestrelAppFixture.ScreenshotDirectory, $"calendar-card-switched-off-{label}-{width}.png"), FullPage = true });
            var axe = await page.RunAxe();
            axe.Violations.ShouldBeEmpty(string.Join("; ", axe.Violations.Select(v => $"{v.Id}: {v.Help}")));

            await page.GetByTestId("move-confirm").ClickAsync();
            await page.ReachAsync("**/admin/appointments/calendar?view=day&date=*");
            var flash = (await page.GetByTestId("flash").TextContentAsync()).ShouldNotBeNull();
            flash.ShouldContain(time);
            flash.ShouldNotContain(gone);
        }
        finally
        {
            await SwitchAsync(tenantId, appointmentId, on: true);
            await app.ClearBookingDataAsync(Slug);
        }
    }

    /// <summary>What the salon's own switches do to the first person and the visit's service; put back at the end for the other walks.</summary>
    private Task SwitchAsync(Guid tenantId, Guid appointmentId, bool on)
        => app.InTenantAsync(tenantId, async services =>
        {
            var db = services.GetRequiredService<SalonDbContext>();
            var serviceId = await db.Appointments.Where(a => a.Id == appointmentId).Select(a => a.ServiceId).SingleAsync();
            var personId = await db.StaffMembers.OrderBy(s => s.SortOrder).Select(s => s.Id).FirstAsync();
            await db.Services.Where(s => s.Id == serviceId).ExecuteUpdateAsync(s => s.SetProperty(x => x.IsActive, on));
            await db.StaffMembers.Where(s => s.Id == personId).ExecuteUpdateAsync(s => s.SetProperty(x => x.IsActive, on).SetProperty(x => x.IsBookable, on));
        });
}