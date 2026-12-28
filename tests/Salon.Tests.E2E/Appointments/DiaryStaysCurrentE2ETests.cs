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
/// An open diary keeps itself current (ADR 0147), on a desk: with the page's clock under the test's hand, half a
/// minute with nothing new leaves the page exactly as it was (not even reloaded); a visit booked elsewhere (online, or
/// at another desk) waits while someone is in a field, and appears by itself once nobody has touched the page for a moment.
/// </summary>
public class DiaryStaysCurrentE2ETests(KestrelAppFixture app) : IClassFixture<KestrelAppFixture>
{
    private const string Slug = "live-diary-walk";
    private const string Email = "owner@live-diary-walk.local";
    private const string Password = "LiveDiary!e2e1";
    private static readonly DateTimeZone London = DateTimeZoneProviders.Tzdb["Europe/London"];

    [Fact]
    public async Task An_open_diary_shows_a_visit_booked_elsewhere_by_itself_and_holds_still_when_nothing_changed()
    {
        var tenantId = await app.EnsureTenantAsync(Slug, "Live Diary Walk", [("Cut", 60, 30m)]);
        await app.EnsureUserAsync(tenantId, Email, "Live Diary Owner", Role.Owner, Password);
        var day = SystemClock.Instance.GetCurrentInstant().InZone(London).Date.PlusDays(1);
        var (staffId, cutId, mayaId) = await SeedDayAsync(tenantId, day);

        await using var context = await app.Browser.NewContextAsync(new BrowserNewContextOptions
        {
            ViewportSize = new ViewportSize { Width = 1280, Height = 900 },
        });
        var page = await context.NewPageAsync();
        await page.Clock.InstallAsync();
        await page.GotoAsync($"{app.TenantUrl(Slug)}/admin/appointments/calendar?view=day&date={LocalDatePattern.Iso.Format(day)}&staff={staffId}");
        await page.GetByLabel("Email").FillAsync(Email);
        await page.GetByLabel("Password").FillAsync(Password);
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Sign in" }).ClickAsync();
        await page.ReachAsync("**/admin/appointments/calendar?*");
        var blocks = page.GetByTestId("calendar-block");
        await Assertions.Expect(blocks).ToHaveCountAsync(1);

        // Half a minute and more with nothing new: the page is the same page, not a reloaded one.
        await page.EvaluateAsync("() => { window.diaryStayed = true; }");
        await LookAfterAsync(page, "00:40");
        await Assertions.Expect(page.GetByTestId("calendar-grid")).ToHaveAttributeAsync("data-stamp", new System.Text.RegularExpressions.Regex(".+"));
        (await page.EvaluateAsync<bool>("() => window.diaryStayed === true")).ShouldBeTrue("nothing changed, so nothing reloaded");

        // Maya books online meanwhile; the next look finds it and the diary shows it without a touch.
        await app.InTenantAsync(tenantId, sp => sp.GetRequiredService<IBookingService>().BookAsync(
            new BookAppointmentRequest(mayaId, staffId, cutId, At(day, 13, 0), AppointmentSource.Online)));

        // Someone is in the date field: the page does not change under their hand, however long they take.
        await page.GetByTestId("jump-date").FocusAsync();
        await LookAfterAsync(page, "01:10");
        (await page.EvaluateAsync<bool>("() => window.diaryStayed === true")).ShouldBeTrue("a field has the focus, so the new visit waits");
        await Assertions.Expect(blocks).ToHaveCountAsync(1);

        // They leave the field: the next look a few seconds later brings the visit in.
        await page.EvaluateAsync("() => document.activeElement.blur()");
        await page.Clock.FastForwardAsync("00:10");

        await Assertions.Expect(blocks).ToHaveCountAsync(2);
        await Assertions.Expect(page.GetByTestId("calendar-grid")).ToContainTextAsync("Maya");
        (await page.EvaluateAsync<bool>("() => window.diaryStayed === true")).ShouldBeFalse("the page was loaded again to show the new visit");
    }

    /// <summary>
    /// Moves the page's clock on and waits for the answer to the look that this sets off. Without the wait the next step
    /// can overtake the answer, and the page then plans its following look later than the test expects it.
    /// </summary>
    private static async Task LookAfterAsync(IPage page, string time)
    {
        var answer = await page.RunAndWaitForResponseAsync(() => page.Clock.FastForwardAsync(time), r => r.Url.Contains("/calendar/stamp", StringComparison.Ordinal));
        (await answer.FinishedAsync()).ShouldBeNull();
        // The page reads the answer in its own turn; two frames later it has planned its next look.
        await page.EvaluateAsync("() => new Promise(done => requestAnimationFrame(() => requestAnimationFrame(done)))");
    }

    private static Instant At(LocalDate day, int hour, int minute) => London.AtLeniently(day.At(new LocalTime(hour, minute))).ToInstant();

    /// <summary>A clean day: Gina works 09:00–17:00, Olivia's cut at 10:00, Maya to book later. Earlier runs' visits are removed.</summary>
    private async Task<(Guid StaffId, Guid CutId, Guid MayaId)> SeedDayAsync(Guid tenantId, LocalDate day)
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

            var cut = await db.Services.SingleAsync(s => s.Name == "Cut");
            var olivia = await ClientAsync(db, "Olivia", "+447700900321", now);
            var maya = await ClientAsync(db, "Maya", "+447700900322", now);
            await db.SaveChangesAsync();

            await sp.GetRequiredService<IBookingService>().BookAsync(new BookAppointmentRequest(olivia.Id, staff.Id, cut.Id, At(day, 10, 0), AppointmentSource.Admin));
            result = (staff.Id, cut.Id, maya.Id);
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