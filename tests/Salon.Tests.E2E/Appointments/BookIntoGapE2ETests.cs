using Deque.AxeCore.Playwright;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using NodaTime;
using NodaTime.Text;
using Salon.Core.Appointments;
using Salon.Core.Clients;
using Salon.Core.Identity;
using Salon.Core.Staff;
using Salon.Data;
using Salon.Services.Appointments;
using Salon.Tests.E2E.Infrastructure;

namespace Salon.Tests.E2E.Appointments;

/// <summary>
/// From the diary's gap band to a booking in the gap, on a phone (ADR 0146): a three-hour colour at 10:00 leaves Gina
/// free 11:00–12:00; tapping that band opens the desk's form with a line saying whose processing time it is, the line
/// stays while the desk finds the client and picks a fringe, the times inside the gap are marked, and the marked 11:00
/// books the fringe into the gap. The form is captured and passes axe.
/// </summary>
public class BookIntoGapE2ETests(KestrelAppFixture app) : IClassFixture<KestrelAppFixture>
{
    private const string Slug = "gap-desk-walk";
    private const string Email = "owner@gap-desk-walk.local";
    private const string Password = "GapDesk!e2e1";
    private static readonly DateTimeZone London = DateTimeZoneProviders.Tzdb["Europe/London"];

    [Fact]
    public async Task On_a_phone_the_desk_books_a_fringe_into_a_colour_s_processing_time_from_the_diary()
    {
        var tenantId = await app.EnsureTenantAsync(Slug, "Gap Desk Walk", [("Colour", 180, 90m), ("Fringe", 30, 10m)]);
        await app.EnsureUserAsync(tenantId, Email, "Gap Desk Owner", Role.Owner, Password);
        var day = SystemClock.Instance.GetCurrentInstant().InZone(London).Date.PlusDays(1);
        var (staffId, fringeId, mayaId) = await SeedDayAsync(tenantId, day);

        await using var context = await app.Browser.NewContextAsync(new BrowserNewContextOptions
        {
            ViewportSize = new ViewportSize { Width = 390, Height = 844 },
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync($"{app.TenantUrl(Slug)}/admin/appointments/calendar?view=day&date={LocalDatePattern.Iso.Format(day)}&staff={staffId}");
        await page.GetByLabel("Email").FillAsync(Email);
        await page.GetByLabel("Password").FillAsync(Password);
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Sign in" }).ClickAsync();
        await page.ReachAsync("**/admin/appointments/calendar?*");

        await page.GetByTestId("calendar-gap").ClickAsync();
        await page.ReachAsync("**/admin/appointments/new?*");
        var hint = page.GetByTestId("gap-hint");
        await Assertions.Expect(hint).ToContainTextAsync("Booking into Olivia's processing time with Gina, 11:00–12:00 (60 min).");

        await page.GetByTestId("client-search").FillAsync("Maya");
        await page.GetByTestId("client-search-submit").ClickAsync();
        await page.Locator($"[data-testid='client-match'][href*='clientId={mayaId}']").ClickAsync();
        await Assertions.Expect(page.GetByTestId("selected-client")).ToContainTextAsync("Maya");
        await Assertions.Expect(hint).ToBeVisibleAsync();

        await page.GetByTestId("service-select").SelectOptionAsync(fringeId.ToString());
        await page.GetByTestId("show-slots").ClickAsync();
        var marked = page.Locator("[data-testid='slot']:has([data-testid='in-gap'])");
        await Assertions.Expect(marked.First).ToContainTextAsync("11:00");
        await Assertions.Expect(hint).ToContainTextAsync("Times that start inside it are marked.");

        // The times at the top of the screen: a full-page capture would draw the phone's fixed menu bar over the line.
        await page.GetByTestId("slots-step").EvaluateAsync("e => e.scrollIntoView({ block: 'start' })");
        // The swapped-in list fades back from pale over 120 ms; the picture waits for it.
        await page.WaitForFunctionAsync("() => document.getAnimations().length === 0");
        await page.ScreenshotAsync(new PageScreenshotOptions
        {
            Path = Path.Combine(KestrelAppFixture.ScreenshotDirectory, "book-into-gap-mobile-390.png"),
        });
        (await page.RunAxe()).Violations.ShouldBeEmpty();

        await marked.First.ClickAsync();
        await page.ReachAsync("**/admin/appointments?date=*");
        await Assertions.Expect(page.GetByTestId("flash")).ToBeVisibleAsync();
        var booked = await FringesAsync(tenantId, mayaId);
        booked.ShouldBe([(staffId, At(day, 11, 0))], "the fringe sits in the colour's processing time, with Gina");
    }

    private static Instant At(LocalDate day, int hour, int minute) => London.AtLeniently(day.At(new LocalTime(hour, minute))).ToInstant();

    private async Task<List<(Guid StaffId, Instant Start)>> FringesAsync(Guid tenantId, Guid clientId)
    {
        var found = new List<(Guid, Instant)>();
        await app.InTenantAsync(tenantId, async sp =>
            found = (await sp.GetRequiredService<SalonDbContext>().Appointments.AsNoTracking()
                    .Where(a => a.ClientId == clientId)
                    .Select(a => new { a.StaffMemberId, a.Start })
                    .ToListAsync())
                .Select(a => (a.StaffMemberId, a.Start)).ToList());
        return found;
    }

    /// <summary>A clean day: Gina works 09:00–17:00, the colour has its gap, Olivia's colour at 10:00, Maya to be booked. Earlier runs' visits are removed.</summary>
    private async Task<(Guid StaffId, Guid FringeId, Guid MayaId)> SeedDayAsync(Guid tenantId, LocalDate day)
    {
        var result = (Guid.Empty, Guid.Empty, Guid.Empty);
        await app.InTenantAsync(tenantId, async sp =>
        {
            var db = sp.GetRequiredService<SalonDbContext>();
            db.Appointments.RemoveRange(await db.Appointments.ToListAsync());
            await db.SaveChangesAsync();

            var now = SystemClock.Instance.GetCurrentInstant();
            var staff = await db.StaffMembers.SingleOrDefaultAsync(s => s.DisplayName == "Gina");
            if (staff is null)
            {
                staff = new StaffMember { DisplayName = "Gina", Colour = "#7C3AED", SortOrder = 1, CreatedAt = now };
                db.StaffMembers.Add(staff);
                foreach (var weekday in WorkingHoursRules.Week)
                {
                    db.WorkingHours.Add(new WorkingHours { StaffMemberId = staff.Id, Day = weekday, Start = new LocalTime(9, 0), End = new LocalTime(17, 0) });
                }
            }

            var colour = await db.Services.SingleAsync(s => s.Name == "Colour");
            colour.ProcessingStartsAfterMinutes = 60;
            colour.ProcessingMinutes = 60;
            var fringe = await db.Services.SingleAsync(s => s.Name == "Fringe");
            var olivia = await ClientAsync(db, "Olivia", "+447700900311", now);
            var maya = await ClientAsync(db, "Maya", "+447700900312", now);
            await db.SaveChangesAsync();

            await sp.GetRequiredService<IBookingService>().BookAsync(new BookAppointmentRequest(olivia.Id, staff.Id, colour.Id, At(day, 10, 0), AppointmentSource.Admin));
            result = (staff.Id, fringe.Id, maya.Id);
        });
        return result;
    }

    private static async Task<Client> ClientAsync(SalonDbContext db, string firstName, string phone, Instant now)
    {
        var client = await db.Clients.SingleOrDefaultAsync(c => c.Phone == phone);
        if (client is null)
        {
            client = new Client { FirstName = firstName, LastName = "Walker", Phone = phone, CreatedAt = now, UpdatedAt = now };
            db.Clients.Add(client);
        }

        return client;
    }
}