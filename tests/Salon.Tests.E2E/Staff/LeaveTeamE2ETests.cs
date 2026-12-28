using Deque.AxeCore.Playwright;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using NodaTime;
using Salon.Core.Appointments;
using Salon.Core.Clients;
using Salon.Core.Identity;
using Salon.Data;
using Salon.Tests.E2E.Infrastructure;
using StaffMember = Salon.Core.Staff.StaffMember;

namespace Salon.Tests.E2E.Staff;

/// <summary>
/// Somebody leaves the team (ADR 0162), on a phone: the owner unticks "Still works here" for Anna, reads which login she
/// has and which visits are still booked with her, opens one, comes back and confirms. The staff list says what was
/// done, and Anna's own page keeps the warning. The page fits 390 px and is axe clean.
/// </summary>
public class LeaveTeamE2ETests(KestrelAppFixture app) : IClassFixture<KestrelAppFixture>
{
    private const string Slug = "leaving-studio";
    private const string OwnerEmail = "owner@leaving-studio.local";
    private const string OwnerPassword = "Leaving-owner-9";
    private const string AnnaEmail = "anna@leaving-studio.local";

    private static readonly DateTimeZone London = DateTimeZoneProviders.Tzdb["Europe/London"];

    [Fact]
    public async Task The_owner_says_goodbye_to_a_stylist_with_visits_still_booked()
    {
        var tenantId = await app.EnsureTenantAsync(Slug, "Leaving Studio", [("Cut & blow-dry", 45, 45m)]);
        await app.EnsureUserAsync(tenantId, OwnerEmail, "Studio Owner", Role.Owner, OwnerPassword);
        await SeedAsync(tenantId);
        await using var context = await app.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = 390, Height = 844 } });
        var page = await context.NewPageAsync();
        (await page.GotoAsync($"{app.TenantUrl(Slug)}/admin/staff")).ShouldNotBeNull().Ok.ShouldBeTrue();
        await page.GetByLabel("Email").FillAsync(OwnerEmail);
        await page.GetByLabel("Password").FillAsync(OwnerPassword);
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Sign in" }).ClickAsync();
        await page.ReachAsync("**/admin/staff");

        // 1. Unticking leads to the page; nothing has happened yet.
        await page.GetByTestId("edit-staff").ClickAsync();
        await page.ReachAsync("**/admin/staff/*/edit");
        await page.GetByLabel("Still works here").UncheckAsync();
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Save changes" }).ClickAsync();
        await page.ReachAsync("**/admin/staff/*/leaving");
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new PageGetByRoleOptions { Level = 1 })).ToHaveTextAsync("Anna Stylist is leaving the team");
        await Assertions.Expect(page.GetByTestId("leaving-not-yet")).ToContainTextAsync("still works here until you confirm below");
        await Assertions.Expect(page.GetByTestId("leaving-visits-count")).ToContainTextAsync("2 visits are still booked with Anna Stylist.");
        await Assertions.Expect(page.GetByTestId("leaving-visit")).ToHaveCountAsync(2);
        await Assertions.Expect(page.GetByTestId("leaving-login-name")).ToHaveTextAsync("Anna");
        await Assertions.Expect(page.GetByLabel("Switch this login off")).ToBeCheckedAsync();
        await page.ScreenshotAsync(new PageScreenshotOptions { Path = Path.Combine(KestrelAppFixture.ScreenshotDirectory, "staff-leaving-mobile-390.png"), FullPage = true });
        (await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth")).ShouldBeLessThanOrEqualTo(390);
        var axe = await page.RunAxe();
        axe.Violations.ShouldBeEmpty(string.Join("; ", axe.Violations.Select(v => $"{v.Id}: {v.Help}")));

        // 2. A visit opens where it can be moved or cancelled, and the way back is the browser's own.
        var leaving = page.Url;
        await page.GetByTestId("leaving-visit").First.GetByRole(AriaRole.Link).ClickAsync();
        await page.ReachAsync("**/admin/appointments/calendar/*");
        await Assertions.Expect(page.Locator("main")).ToContainTextAsync("Olivia Brown");
        await page.GotoAsync(leaving);

        // 3. Confirmed: the list says what was done and what is left.
        await page.GetByTestId("leaving-confirm").ClickAsync();
        await page.ReachAsync("**/admin/staff");
        await Assertions.Expect(page.GetByTestId("flash")).ToHaveTextAsync("“Anna Stylist” no longer works here. Their login is off. 2 visits are still booked with Anna Stylist.");
        await Assertions.Expect(page.GetByTestId("badge-inactive")).ToHaveCountAsync(1);

        // 4. Her own page keeps saying so.
        await page.GetByTestId("edit-staff").ClickAsync();
        await page.ReachAsync("**/admin/staff/*/edit");
        await Assertions.Expect(page.GetByTestId("leaving-note")).ToContainTextAsync("2 visits are still booked with Anna Stylist.");
        await Assertions.Expect(page.GetByTestId("leaving-note")).Not.ToContainTextAsync("login");
        await page.ScreenshotAsync(new PageScreenshotOptions { Path = Path.Combine(KestrelAppFixture.ScreenshotDirectory, "staff-left-note-mobile-390.png") });
        (await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth")).ShouldBeLessThanOrEqualTo(390);
        await page.GetByTestId("leaving-note-link").ClickAsync();
        await page.ReachAsync("**/admin/staff/*/leaving");
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new PageGetByRoleOptions { Level = 1 })).ToHaveTextAsync("Anna Stylist no longer works here");
        await Assertions.Expect(page.GetByTestId("leaving-confirm")).ToHaveCountAsync(0);
    }

    /// <summary>Anna, with a login of her own and two visits in the coming days. What earlier runs left goes first.</summary>
    private Task SeedAsync(Guid tenantId) => app.InTenantAsync(tenantId, async services =>
    {
        var db = services.GetRequiredService<SalonDbContext>();
        await db.Appointments.ExecuteDeleteAsync();
        await db.StaffMembers.ExecuteDeleteAsync();
        await db.Clients.ExecuteDeleteAsync();
        await db.Users.Where(u => u.Email == AnnaEmail).ExecuteDeleteAsync();
        await app.EnsureUserAsync(tenantId, AnnaEmail, "Anna", Role.Staff, "Anna-chair-9");

        var now = SystemClock.Instance.GetCurrentInstant();
        var today = now.InZone(London).Date;
        var service = await db.Services.SingleAsync();
        var login = await db.Users.SingleAsync(u => u.Email == AnnaEmail);
        var anna = new StaffMember { DisplayName = "Anna Stylist", Colour = "#BE185D", UserId = login.Id, CreatedAt = now };
        var olivia = new Client { FirstName = "Olivia", LastName = "Brown", Phone = "+447700900123", CreatedAt = now, UpdatedAt = now };
        db.StaffMembers.Add(anna);
        db.Clients.Add(olivia);
        foreach (var daysAhead in new[] { 1, 8 })
        {
            var start = London.AtLeniently(today.PlusDays(daysAhead).At(new LocalTime(11, 0))).ToInstant();
            db.Appointments.Add(new Appointment
            {
                TenantId = tenantId,
                ClientId = olivia.Id,
                StaffMemberId = anna.Id,
                ServiceId = service.Id,
                Start = start,
                End = start + service.Duration,
                Status = AppointmentStatus.Booked,
                Source = AppointmentSource.Admin,
                PriceAmount = service.Price,
                Currency = service.Currency,
                DurationMinutes = (int)service.Duration.TotalMinutes,
                CreatedAt = now,
            });
        }

        await db.SaveChangesAsync();
    });
}