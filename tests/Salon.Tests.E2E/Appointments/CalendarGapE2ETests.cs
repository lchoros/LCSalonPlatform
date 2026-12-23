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
/// The diary with a processing gap (ADR 0135 step 4), in a real browser: a three-hour colour (60 minutes, a 60-minute
/// gap, 60 minutes) and a cut the desk booked into its gap are drawn as "1/2", the cut and "2/2", one above the other at
/// full width; on a desktop, dragging the SECOND part two hours down moves the whole visit to start two hours later
/// (the drop proposes the visit's start, not the part's), its gap with it. Both sizes are captured and pass axe.
/// </summary>
public class CalendarGapE2ETests(KestrelAppFixture app) : IClassFixture<KestrelAppFixture>
{
    private const string Slug = "gap-walk";
    private const string Email = "owner@gap-walk.local";
    private const string Password = "GapWalk!e2e1";
    private static readonly DateTimeZone London = DateTimeZoneProviders.Tzdb["Europe/London"];

    [Theory]
    [InlineData("mobile", 390, 844)]
    [InlineData("desktop", 1280, 900)]
    public async Task A_visit_with_a_gap_shows_its_two_parts_and_dragging_the_second_moves_the_whole_visit(string label, int width, int height)
    {
        var tenantId = await app.EnsureTenantAsync(Slug, "Gap Walk", [("Colour", 180, 90m), ("Cut", 60, 30m)]);
        await app.EnsureUserAsync(tenantId, Email, "Gap Walk Owner", Role.Owner, Password);
        var day = SystemClock.Instance.GetCurrentInstant().InZone(London).Date.PlusDays(1);
        var (staffId, colourId, cutId) = await SeedDayAsync(tenantId, day);
        var iso = LocalDatePattern.Iso.Format(day);

        await using var context = await app.Browser.NewContextAsync(new BrowserNewContextOptions
        {
            ViewportSize = new ViewportSize { Width = width, Height = height },
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync($"{app.TenantUrl(Slug)}/admin/appointments/calendar?view=day&date={iso}&staff={staffId}");
        await page.GetByLabel("Email").FillAsync(Email);
        await page.GetByLabel("Password").FillAsync(Password);
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Sign in" }).ClickAsync();
        await page.ReachAsync("**/admin/appointments/calendar?*");

        var colourParts = page.Locator($"[data-testid='calendar-block'][data-appointment-id='{colourId}']");
        (await colourParts.CountAsync()).ShouldBe(2, "the colour is drawn as its two active parts");
        (await colourParts.Nth(0).TextContentAsync()).ShouldNotBeNull().ShouldContain("1/2");
        (await colourParts.Nth(1).TextContentAsync()).ShouldNotBeNull().ShouldContain("2/2");
        (await page.Locator($"[data-testid='calendar-block'][data-appointment-id='{cutId}']").CountAsync()).ShouldBe(1);
        (await page.GetByTestId("calendar-gap").CountAsync()).ShouldBe(1);

        var styled = await page.EvaluateAsync<bool>("() => Array.from(document.styleSheets).some(s => s.href && s.cssRules.length > 0)");
        if (styled)
        {
            // One above the other at full width: the cut's box sits between the two parts and as wide as they are.
            var first = (await colourParts.Nth(0).BoundingBoxAsync()).ShouldNotBeNull();
            var cut = (await page.Locator($"[data-testid='calendar-block'][data-appointment-id='{cutId}']").BoundingBoxAsync()).ShouldNotBeNull();
            var second = (await colourParts.Nth(1).BoundingBoxAsync()).ShouldNotBeNull();
            cut.Width.ShouldBe(first.Width, 1, "the cut in the gap is not squeezed into a side lane");
            cut.Y.ShouldBeGreaterThanOrEqualTo(first.Y + first.Height - 1);
            second.Y.ShouldBeGreaterThanOrEqualTo(cut.Y + cut.Height - 1);
            (await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth")).ShouldBeLessThanOrEqualTo(width);
        }

        await page.ScreenshotAsync(new PageScreenshotOptions
        {
            Path = Path.Combine(KestrelAppFixture.ScreenshotDirectory, $"calendar-gap-{label}-{width}.png"),
            FullPage = true,
        });
        (await page.RunAxe()).Violations.ShouldBeEmpty();

        if (styled && width >= 1024)
        {
            // Drag "2/2" eight rows (two hours) down. The script must post the VISIT's new start, 12:00: posting the
            // part's own row would ask for 14:00 instead.
            // A fresh load first, as the calendar walk does: the sign-in redirect's page transition is over.
            await page.GotoAsync(page.Url);
            await page.ReachAsync("**/admin/appointments/calendar?view=day&date=*");
            await Assertions.Expect(colourParts.Nth(1)).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("is-draggable"));
            var box = (await colourParts.Nth(1).BoundingBoxAsync()).ShouldNotBeNull();
            var rowHeight = await page.Locator("[data-testid='calendar-column'] [data-row='1']").First.EvaluateAsync<float>("e => e.getBoundingClientRect().height");
            var x = box.X + (box.Width / 2);
            var y = box.Y + Math.Min(box.Height / 2, 6);
            await page.Mouse.MoveAsync(x, y);
            await page.Mouse.DownAsync();
            await page.Mouse.MoveAsync(x, y + (rowHeight * 4), new MouseMoveOptions { Steps = 8 });
            await page.Mouse.MoveAsync(x, y + (rowHeight * 8), new MouseMoveOptions { Steps = 8 });
            await page.Mouse.UpAsync();

            var answer = page.Locator("[data-testid='flash'], [data-testid='drag-message']").First;
            await Assertions.Expect(answer).ToBeVisibleAsync();
            (await answer.GetAttributeAsync("data-testid")).ShouldBe("flash", await answer.TextContentAsync());
            var moved = await AppointmentAsync(tenantId, colourId);
            moved.Start.ShouldBe(At(day, 12, 0), "the whole visit moved two hours, not the part");
            moved.GapStart.ShouldBe(At(day, 13, 0), "its gap moved with it");
            (await page.Locator($"[data-testid='calendar-block'][data-appointment-id='{colourId}']").CountAsync()).ShouldBe(2);
            await Assertions.Expect(page.GetByTestId("calendar-gap")).ToBeVisibleAsync();
            await page.ScreenshotAsync(new PageScreenshotOptions
            {
                Path = Path.Combine(KestrelAppFixture.ScreenshotDirectory, $"calendar-gap-free-{label}-{width}.png"),
                FullPage = true,
            });
        }
    }

    /// <summary>
    /// ADR 0135 step 5 on a phone: the colour's card offers its processing time, 60 minutes chosen; picking 75 and
    /// pressing Change lands on the calendar with what changed, the second part 15 minutes later. Its own salon, so the
    /// walk above is not disturbed.
    /// </summary>
    [Fact]
    public async Task The_card_stretches_a_visit_s_gap_on_a_phone()
    {
        const string slug = "gap-stretch-walk";
        const string email = "owner@gap-stretch-walk.local";
        var tenantId = await app.EnsureTenantAsync(slug, "Gap Stretch Walk", [("Colour", 180, 90m), ("Cut", 60, 30m)]);
        await app.EnsureUserAsync(tenantId, email, "Gap Stretch Owner", Role.Owner, Password);
        var day = SystemClock.Instance.GetCurrentInstant().InZone(London).Date.PlusDays(1);
        var (_, colourId, _) = await SeedDayAsync(tenantId, day);

        await using var context = await app.Browser.NewContextAsync(new BrowserNewContextOptions
        {
            ViewportSize = new ViewportSize { Width = 390, Height = 844 },
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync($"{app.TenantUrl(slug)}/admin/appointments/calendar/{colourId}");
        await page.GetByLabel("Email").FillAsync(email);
        await page.GetByLabel("Password").FillAsync(Password);
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Sign in" }).ClickAsync();
        await page.ReachAsync($"**/admin/appointments/calendar/{colourId}");

        var length = page.GetByTestId("gap-minutes");
        (await length.InputValueAsync()).ShouldBe("60");
        await length.SelectOptionAsync("75");
        await page.GetByTestId("gap-form").ScrollIntoViewIfNeededAsync();
        await page.ScreenshotAsync(new PageScreenshotOptions
        {
            Path = Path.Combine(KestrelAppFixture.ScreenshotDirectory, "calendar-gap-stretch-mobile-390.png"),
            FullPage = true,
        });
        (await page.RunAxe()).Violations.ShouldBeEmpty();

        await page.GetByTestId("gap-change").ClickAsync();
        await page.ReachAsync("**/admin/appointments/calendar?*");
        await Assertions.Expect(page.GetByTestId("flash")).ToContainTextAsync("is now 75 minutes");
        var stretched = await AppointmentAsync(tenantId, colourId);
        (stretched.GapEnd, stretched.End).ShouldBe(((Instant?)At(day, 12, 15), At(day, 13, 15)));
    }

    private static Instant At(LocalDate day, int hour, int minute) => London.AtLeniently(day.At(new LocalTime(hour, minute))).ToInstant();

    private async Task<Appointment> AppointmentAsync(Guid tenantId, Guid appointmentId)
    {
        Appointment? found = null;
        await app.InTenantAsync(tenantId, async sp =>
            found = await sp.GetRequiredService<SalonDbContext>().Appointments.AsNoTracking().SingleAsync(a => a.Id == appointmentId));
        return found.ShouldNotBeNull();
    }

    /// <summary>
    /// A clean day for the walk: one person working 09:00–17:00 every day, the colour given its gap, two clients, and
    /// the colour at 10:00 with a cut at 11:00 inside its gap, both booked by the desk. Earlier runs' visits are removed.
    /// </summary>
    private async Task<(Guid StaffId, Guid ColourId, Guid CutId)> SeedDayAsync(Guid tenantId, LocalDate day)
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
            var cut = await db.Services.SingleAsync(s => s.Name == "Cut");
            var olivia = await ClientAsync(db, "Olivia", "+447700900301", now);
            var maya = await ClientAsync(db, "Maya", "+447700900302", now);
            await db.SaveChangesAsync();

            var booking = sp.GetRequiredService<IBookingService>();
            var colourVisit = await booking.BookAsync(new BookAppointmentRequest(olivia.Id, staff.Id, colour.Id, At(day, 10, 0), AppointmentSource.Admin));
            var cutVisit = await booking.BookAsync(new BookAppointmentRequest(maya.Id, staff.Id, cut.Id, At(day, 11, 0), AppointmentSource.Admin));
            result = (staff.Id, colourVisit.Id, cutVisit.Id);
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