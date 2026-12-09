using System.Globalization;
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
using WorkingHours = Salon.Core.Staff.WorkingHours;

namespace Salon.Tests.E2E.Staff;

/// <summary>
/// A login belongs to a person, and that person has their own day (ADR 0125), on a phone: the owner adds a login for
/// the stylist Anna and says it is hers; Anna signs in, lands on the dashboard as everybody does, opens My day from the
/// bar, sees her own visit with the client's name and not Ben's, moves to tomorrow and
/// back. Both pages fit 390 px and are axe clean.
/// </summary>
public class MyDayE2ETests(KestrelAppFixture app) : IClassFixture<KestrelAppFixture>
{
    private const string Slug = "myday-studio";
    private const string OwnerEmail = "owner@myday-studio.local";
    private const string OwnerPassword = "MyDay-owner-9";

    private static readonly DateTimeZone London = DateTimeZoneProviders.Tzdb["Europe/London"];

    [Fact]
    public async Task The_owner_links_a_login_to_a_stylist_who_then_opens_her_own_day()
    {
        var tenantId = await app.EnsureTenantAsync(Slug, "My Day Studio", [("Cut & blow-dry", 45, 45m)]);
        await app.EnsureUserAsync(tenantId, OwnerEmail, "Studio Owner", Role.Owner, OwnerPassword);
        await SeedDayAsync(tenantId);

        // A login no earlier run can have left behind: an email is unique per salon.
        var suffix = Random.Shared.Next(100_000, 999_999).ToString(CultureInfo.InvariantCulture);
        var annaEmail = $"anna-{suffix}@myday-studio.local";
        var phone = new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = 390, Height = 844 } };

        // 1. The owner adds Anna's login and says whose it is.
        await using var ownerContext = await app.Browser.NewContextAsync(phone);
        var owner = await ownerContext.NewPageAsync();
        (await owner.GotoAsync($"{app.TenantUrl(Slug)}/admin/settings/team")).ShouldNotBeNull().Ok.ShouldBeTrue();
        await owner.GetByLabel("Email").FillAsync(OwnerEmail);
        await owner.GetByLabel("Password").FillAsync(OwnerPassword);
        await owner.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Sign in" }).ClickAsync();
        await owner.ReachAsync("**/admin/settings/team");

        await owner.GetByRole(AriaRole.Link, new PageGetByRoleOptions { Name = "Add a login" }).ClickAsync();
        await owner.ReachAsync("**/admin/settings/team/new");
        await owner.GetByLabel("Name", new PageGetByLabelOptions { Exact = true }).FillAsync($"Anna {suffix}");
        await owner.GetByLabel("Email").FillAsync(annaEmail);
        await owner.GetByLabel("Staff", new PageGetByLabelOptions { Exact = true }).CheckAsync();
        await owner.GetByLabel("This login belongs to").SelectOptionAsync(new SelectOptionValue { Label = "Anna Stylist" });
        await owner.GetByLabel("Starting password").FillAsync("Anna-chair-9");
        await owner.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Add a login" }).ClickAsync();
        await owner.ReachAsync("**/admin/settings/team");

        var row = owner.GetByTestId("team-login").Filter(new LocatorFilterOptions { HasText = annaEmail });
        await Assertions.Expect(row.GetByTestId("team-login-person")).ToHaveTextAsync("Belongs to Anna Stylist");
        (await owner.EvaluateAsync<int>("() => document.documentElement.scrollWidth")).ShouldBeLessThanOrEqualTo(390);
        // The phone's bar is fixed: at the end of the page it sits under the last row instead of over it.
        await owner.EvaluateAsync("() => window.scrollTo(0, document.documentElement.scrollHeight)");
        await owner.ScreenshotAsync(new PageScreenshotOptions
        {
            Path = Path.Combine(KestrelAppFixture.ScreenshotDirectory, "team-login-linked-mobile-390.png"),
            FullPage = true,
        });
        var axe = await owner.RunAxe();
        axe.Violations.ShouldBeEmpty(string.Join("; ", axe.Violations.Select(v => $"{v.Id}: {v.Help}")));

        // 2. Anna signs in with what she was handed and starts on the dashboard, as everybody does (owner 2026-12-09);
        //    My day is one tap away in the phone's bar: her client, not Ben's.
        await using var annaContext = await app.Browser.NewContextAsync(phone);
        var anna = await annaContext.NewPageAsync();
        (await anna.GotoAsync($"{app.TenantUrl(Slug)}/account/login")).ShouldNotBeNull().Ok.ShouldBeTrue();
        await anna.GetByLabel("Email").FillAsync(annaEmail);
        await anna.GetByLabel("Password").FillAsync("Anna-chair-9");
        await anna.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Sign in" }).ClickAsync();
        await anna.ReachAsync(url => new Uri(url).AbsolutePath == "/admin");
        await Assertions.Expect(anna.GetByTestId("dashboard")).ToBeVisibleAsync();
        await anna.GetByTestId("bottom-my-day").ClickAsync();
        await anna.ReachAsync(url => new Uri(url).AbsolutePath == "/admin/my-day");

        await Assertions.Expect(anna.GetByRole(AriaRole.Heading, new PageGetByRoleOptions { Name = "My day", Level = 1 })).ToBeVisibleAsync();
        await Assertions.Expect(anna.GetByTestId("my-day-person")).ToHaveTextAsync("Anna Stylist");
        await Assertions.Expect(anna.GetByTestId("my-visit-client")).ToHaveTextAsync(["Olivia Brown"]);
        await Assertions.Expect(anna.GetByTestId("my-visits")).Not.ToContainTextAsync("Noah");
        await Assertions.Expect(anna.GetByTestId("bottom-my-day")).ToHaveAttributeAsync("aria-current", "true");
        (await anna.Locator("main").InnerTextAsync()).ShouldNotContain("07700");
        await anna.EvaluateAsync("() => window.scrollTo(0, document.documentElement.scrollHeight)");
        await anna.ScreenshotAsync(new PageScreenshotOptions
        {
            Path = Path.Combine(KestrelAppFixture.ScreenshotDirectory, "staff-my-day-mobile-390.png"),
            FullPage = true,
        });
        (await anna.EvaluateAsync<int>("() => document.documentElement.scrollWidth")).ShouldBeLessThanOrEqualTo(390);
        var annaAxe = await anna.RunAxe();
        annaAxe.Violations.ShouldBeEmpty(string.Join("; ", annaAxe.Violations.Select(v => $"{v.Id}: {v.Help}")));

        // 3. Tomorrow and back.
        await anna.GetByRole(AriaRole.Link, new PageGetByRoleOptions { Name = "Next day" }).ClickAsync();
        await anna.ReachAsync("**/admin/my-day?date=*");
        await Assertions.Expect(anna.GetByTestId("my-visit-client")).ToHaveTextAsync(["Priya Patel"]);
        await anna.GetByRole(AriaRole.Link, new PageGetByRoleOptions { Name = "Previous day" }).ClickAsync();
        await Assertions.Expect(anna.GetByTestId("my-visit-client")).ToHaveTextAsync(["Olivia Brown"]);

        // 4. The owner, who also cuts, says their own login is Ben's: My day joins the six places of the phone's bar
        //    on the very next page, and it fits.
        await owner.GetByTestId("team-login").Filter(new LocatorFilterOptions { HasText = OwnerEmail })
            .GetByRole(AriaRole.Link, new LocatorGetByRoleOptions { Name = "Change" }).ClickAsync();
        await owner.ReachAsync("**/admin/settings/team/*");
        await owner.GetByLabel("This login belongs to").SelectOptionAsync(new SelectOptionValue { Label = "Ben Barber" });
        await owner.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Save" }).ClickAsync();
        await owner.ReachAsync(url => new Uri(url).AbsolutePath == "/admin/settings/team");
        await owner.GetByTestId("bottom-my-day").ClickAsync();
        await owner.ReachAsync("**/admin/my-day");
        await Assertions.Expect(owner.GetByTestId("my-visit-client")).ToHaveTextAsync(["Noah Smith"]);
        await Assertions.Expect(owner.GetByTestId("my-visit-link")).ToHaveCountAsync(1);
        await owner.ScreenshotAsync(new PageScreenshotOptions { Path = Path.Combine(KestrelAppFixture.ScreenshotDirectory, "owner-my-day-mobile-390.png") });
        (await owner.EvaluateAsync<int>("() => document.documentElement.scrollWidth")).ShouldBeLessThanOrEqualTo(390);
    }

    /// <summary>
    /// Anna Stylist and Ben Barber, both in 9 to 5 every day. Today at 11:00 Anna cuts Olivia Brown and Ben cuts Noah
    /// Smith; tomorrow at 10:00 Anna cuts Priya Patel. Earlier runs' people, clients and visits go first.
    /// </summary>
    private Task SeedDayAsync(Guid tenantId) => app.InTenantAsync(tenantId, async services =>
    {
        var db = services.GetRequiredService<SalonDbContext>();
        await db.ConsultationRecords.ExecuteDeleteAsync();
        await db.Appointments.ExecuteDeleteAsync();
        await db.StaffMembers.ExecuteDeleteAsync();
        await db.Clients.ExecuteDeleteAsync();
        // Logins earlier runs of this walk added for Anna; the owner's own stays.
        await db.Users.Where(u => u.Email.StartsWith("anna-")).ExecuteDeleteAsync();

        var now = SystemClock.Instance.GetCurrentInstant();
        var today = now.InZone(London).Date;
        var service = await db.Services.SingleAsync();
        var annaRow = new StaffMember { DisplayName = "Anna Stylist", Colour = "#BE185D", SortOrder = 1, CreatedAt = now };
        var benRow = new StaffMember { DisplayName = "Ben Barber", Colour = "#1D4ED8", SortOrder = 2, CreatedAt = now };
        db.StaffMembers.AddRange(annaRow, benRow);
        foreach (var day in Enum.GetValues<IsoDayOfWeek>().Where(d => d != IsoDayOfWeek.None))
        {
            db.WorkingHours.Add(new WorkingHours { StaffMemberId = annaRow.Id, Day = day, Start = new LocalTime(9, 0), End = new LocalTime(17, 0) });
            db.WorkingHours.Add(new WorkingHours { StaffMemberId = benRow.Id, Day = day, Start = new LocalTime(9, 0), End = new LocalTime(17, 0) });
        }

        Client NewClient(string first, string last, string phoneNumber)
            => new() { FirstName = first, LastName = last, Phone = phoneNumber, CreatedAt = now, UpdatedAt = now };
        var olivia = NewClient("Olivia", "Brown", "+447700900123");
        var noah = NewClient("Noah", "Smith", "+447700900456");
        var priya = NewClient("Priya", "Patel", "+447700900789");
        db.Clients.AddRange(olivia, noah, priya);

        Appointment Visit(Client client, StaffMember person, LocalDate day, int hour)
        {
            var start = London.AtLeniently(day.At(new LocalTime(hour, 0))).ToInstant();
            return new Appointment
            {
                TenantId = tenantId,
                ClientId = client.Id,
                StaffMemberId = person.Id,
                ServiceId = service.Id,
                Start = start,
                End = start + service.Duration,
                Status = AppointmentStatus.Booked,
                Source = AppointmentSource.Admin,
                PriceAmount = service.Price,
                Currency = service.Currency,
                DurationMinutes = (int)service.Duration.TotalMinutes,
                CreatedAt = now,
            };
        }

        db.Appointments.AddRange(
            Visit(olivia, annaRow, today, 11),
            Visit(noah, benRow, today, 11),
            Visit(priya, annaRow, today.PlusDays(1), 10));
        await db.SaveChangesAsync();
    });
}