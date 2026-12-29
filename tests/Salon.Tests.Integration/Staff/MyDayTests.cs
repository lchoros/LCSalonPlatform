using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Salon.Core.Appointments;
using Salon.Core.Catalog;
using Salon.Core.Identity;
using Salon.Core.Staff;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Tests.Integration.Clients;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Staff;

/// <summary>
/// "My day" (ADR 0125): a login linked to a person opens <c>/admin/my-day</c> and sees that person's own visits of a
/// day — time, length, service, status and the client's name — and nothing to reach the client by, no money and
/// nobody else's day, whatever the address says. The person comes from the link alone, read on every request, so a
/// link the owner changes applies at once. Below the day: the person's hours for that week and their coming time off,
/// read only. Every login lands on the dashboard after signing in, linked or not (owner 2026-12-09); My day is in the menu.
/// </summary>
[Collection(SharedDatabase.Name)]
public partial class MyDayTests(SalonWebApplicationFactory factory) : IAsyncLifetime
{
    private const string HostA = "studio-20.localhost";
    private const string HostB = "salon-pl.localhost";
    private const string MyDayPath = "/admin/my-day";
    private const string Phone = "+447700900123";
    private const string Email = "olivia@example.com";
    private const string ClientNote = "Allergic to latex";
    private const string VisitNote = "Wants the same colour as last time";

    private static readonly DateTimeZone London = DateTimeZoneProviders.Tzdb["Europe/London"];
    private static readonly LocalDate Today = SystemClock.Instance.GetCurrentInstant().InZone(London).Date;

    private Tenant _studio = null!;
    private Tenant _polish = null!;
    private Seeded _day = null!;

    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        _studio = await factory.CreateTenantAsync("studio-20", name: "Studio 20");
        _polish = await factory.CreateTenantAsync("salon-pl", "pl-PL", "PLN", "Salon PL");
        _day = await SeedAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task A_staff_login_sees_only_its_persons_visits_with_the_clients_name_and_nothing_to_reach_them()
    {
        using var anna = await LinkedClientAsync(Role.Staff, "anna@studio-20.test", _day.Anna);

        var page = await GetOkAsync(anna, MyDayPath);

        page.ShouldContain("data-testid=\"my-day-person\">Anna Stylist<");
        page.ShouldContain($"datetime=\"{Iso(Today)}\" data-testid=\"my-day-date\"");
        Regex.Count(page, "data-testid=\"my-visit\"").ShouldBe(2, "Anna's cut and colour; the cancelled one and Ben's are not hers to see");
        page.ShouldContain("data-testid=\"my-visit-client\">Olivia Brown<");
        page.ShouldContain("data-testid=\"my-visit-time\">10:00–10:30<");
        page.ShouldContain("data-testid=\"my-visit-length\">30 min<");
        page.ShouldContain("data-testid=\"my-visit-service\">Cut<");
        page.ShouldContain("data-testid=\"my-visit-service\">Colour<");
        page.ShouldContain("data-testid=\"my-visit-status\">Confirmed<");
        page.IndexOf("Cut<", StringComparison.Ordinal).ShouldBeLessThan(page.IndexOf("Colour<", StringComparison.Ordinal), "in time order");

        // Somebody else's day is not on the page in any form.
        page.ShouldNotContain("Noah");
        page.ShouldNotContain("Ben Barber");
        page.ShouldNotContain(_day.BensVisit.ToString());

        // Nothing to reach the client by, nothing they told the salon, no money, no way to the card.
        page.ShouldNotContain(Phone);
        page.ShouldNotContain("7700");
        page.ShouldNotContain(Email);
        page.ShouldNotContain(ClientNote);
        page.ShouldNotContain(VisitNote);
        page.ShouldNotContain("£");
        page.ShouldNotContain("/admin/appointments/calendar/");
        page.ShouldNotContain("/admin/clients/");
        page.ShouldNotContain("data-testid=\"my-visit-link\"");

        // The menu offers the way here.
        page.ShouldContain("data-testid=\"nav-my-day\"");
        page.ShouldContain("data-testid=\"bottom-my-day\"");
    }

    [Fact]
    public async Task No_address_shows_anybody_elses_day()
    {
        using var anna = await LinkedClientAsync(Role.Staff, "anna@studio-20.test", _day.Anna);

        foreach (var path in new[]
        {
            $"{MyDayPath}?staffMemberId={_day.Ben}",
            $"{MyDayPath}?StaffMemberId={_day.Ben}&staff={_day.Ben}&id={_day.Ben}&person={_day.Ben}&userId={_day.BenLogin}",
            $"{MyDayPath}?date={Iso(Today)}&staffMemberId={_day.Ben}",
        })
        {
            var page = await GetOkAsync(anna, path);
            page.ShouldContain("data-testid=\"my-day-person\">Anna Stylist<", customMessage: path);
            page.ShouldNotContain("Noah", customMessage: path);
            page.ShouldNotContain("Ben Barber", customMessage: path);
        }

        // A person in the address is no address at all, and the page takes no form.
        (await anna.GetAsync(new Uri($"{MyDayPath}/{_day.Ben}", UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        using var posted = await anna.PostAsync(new Uri(MyDayPath, UriKind.Relative), new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["StaffMemberId"] = _day.Ben.ToString(),
        }));
        ((int)posted.StatusCode).ShouldBeOneOf(404, 405);

        // The only form on the page is the layout's sign-out.
        var day = await GetOkAsync(anna, MyDayPath);
        FormTag().Matches(day).Select(m => m.Value).ShouldAllBe(form => form.Contains("action=\"/account/logout\""));
    }

    [Fact]
    public async Task A_login_of_another_salon_sees_only_its_own_person()
    {
        var kasia = await PersonAsync(_polish.Id, "Kasia Fryzjerka");
        await factory.CreateUserAsync(_polish.Id, "kasia@salon-pl.test", Role.Staff);
        await LinkAsync(_polish.Id, kasia, "kasia@salon-pl.test");
        using var theirs = factory.ClientFor(HostB);
        (await IdentityTestClient.LoginAsync(theirs, "kasia@salon-pl.test", IdentityTestClient.Password)).StatusCode.ShouldBe(HttpStatusCode.Redirect);

        var page = await GetOkAsync(theirs, $"{MyDayPath}?staffMemberId={_day.Anna}&date={Iso(Today)}");
        page.ShouldContain("data-testid=\"my-day-person\">Kasia Fryzjerka<");
        page.ShouldNotContain("Anna Stylist");
        page.ShouldNotContain("Olivia");
        page.ShouldNotContain("data-testid=\"my-visit\"");

        // Salon A's linked login carried to salon B's host is not signed in there at all.
        await factory.CreateUserAsync(_studio.Id, "anna@studio-20.test", Role.Staff);
        await LinkAsync(_studio.Id, _day.Anna, "anna@studio-20.test");
        using var annaA = factory.ClientFor(HostA);
        var cookie = IdentityTestClient.AuthCookie(await IdentityTestClient.LoginAsync(annaA, "anna@studio-20.test", IdentityTestClient.Password)).ShouldNotBeNull();
        using var annaOnB = factory.ClientFor(HostB, handleCookies: false);
        annaOnB.DefaultRequestHeaders.Add("Cookie", cookie);
        var response = await annaOnB.GetAsync(new Uri($"{MyDayPath}?staffMemberId={_day.Anna}", UriKind.Relative));
        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        response.Headers.Location.ShouldNotBeNull().AbsolutePath.ShouldBe("/account/login");
    }

    [Fact]
    public async Task The_day_moves_back_and_forward_within_its_window()
    {
        using var anna = await LinkedClientAsync(Role.Staff, "anna@studio-20.test", _day.Anna);

        var today = await GetOkAsync(anna, MyDayPath);
        today.ShouldContain($"data-testid=\"my-day-prev\" href=\"{MyDayPath}?date={Iso(Today.PlusDays(-1))}\"");
        today.ShouldContain($"data-testid=\"my-day-next\" href=\"{MyDayPath}?date={Iso(Today.PlusDays(1))}\"");
        today.ShouldContain($"data-testid=\"my-day-today\" href=\"{MyDayPath}\"");

        var tomorrow = await GetOkAsync(anna, $"{MyDayPath}?date={Iso(Today.PlusDays(1))}");
        tomorrow.ShouldContain($"datetime=\"{Iso(Today.PlusDays(1))}\" data-testid=\"my-day-date\"");
        Regex.Count(tomorrow, "data-testid=\"my-visit\"").ShouldBe(1);
        tomorrow.ShouldContain("data-testid=\"my-visit-time\">09:00–09:45<");

        var yesterday = await GetOkAsync(anna, $"{MyDayPath}?date={Iso(Today.PlusDays(-1))}");
        Regex.Count(yesterday, "data-testid=\"my-visit\"").ShouldBe(1);
        yesterday.ShouldContain("data-testid=\"my-visit-status\">Completed<");

        // A day with nothing booked says so.
        (await GetOkAsync(anna, $"{MyDayPath}?date={Iso(Today.PlusDays(2))}")).ShouldContain("data-testid=\"my-day-empty\"");

        // 14 days back and a year ahead, as far as the desk books (ADR 0171): further is the edge, and the edge has no way further.
        var far = await GetOkAsync(anna, $"{MyDayPath}?date={Iso(Today.PlusDays(400))}");
        far.ShouldContain($"datetime=\"{Iso(Today.PlusDays(365))}\" data-testid=\"my-day-date\"");
        far.ShouldNotContain("data-testid=\"my-day-next\"");
        far.ShouldContain("data-testid=\"my-day-prev\"");
        var past = await GetOkAsync(anna, $"{MyDayPath}?date={Iso(Today.PlusDays(-400))}");
        past.ShouldContain($"datetime=\"{Iso(Today.PlusDays(-14))}\" data-testid=\"my-day-date\"");
        past.ShouldNotContain("data-testid=\"my-day-prev\"");

        // Nonsense is today.
        (await GetOkAsync(anna, $"{MyDayPath}?date=yesterday")).ShouldContain($"datetime=\"{Iso(Today)}\" data-testid=\"my-day-date\"");
    }

    [Fact]
    public async Task The_week_s_hours_and_the_coming_time_off_are_shown_read_only()
    {
        using var anna = await LinkedClientAsync(Role.Staff, "anna@studio-20.test", _day.Anna);

        var page = await GetOkAsync(anna, MyDayPath);

        // Seven days of the shown day's week; Anna works every day 9 to 5, Ben's Saturday is not hers.
        Regex.Count(page, "data-testid=\"my-week-day\"").ShouldBe(7);
        Regex.Count(page, "data-testid=\"my-week-hours\">09:00–17:00<").ShouldBeGreaterThanOrEqualTo(6);
        page.ShouldNotContain("10:00–14:00");

        // Her holiday next week is listed, Ben's day off is not.
        page.ShouldContain("data-testid=\"my-time-off-entry\"");
        Regex.Count(page, "data-testid=\"my-time-off-entry\"").ShouldBe(1);
        page.ShouldNotContain("Ben's day off");
        page.ShouldNotContain("/admin/staff/", Case.Sensitive, "no way to the pages that change hours or time off");
    }

    [Fact]
    public async Task A_login_that_is_not_linked_gets_a_friendly_page()
    {
        using var staff = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Staff, "nobody@studio-20.test");

        using var response = await staff.GetAsync(new Uri(MyDayPath, UriKind.Relative));
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var page = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
        page.ShouldContain("data-testid=\"my-day-not-linked\"");
        page.ShouldContain("Your login is not linked to a person yet. Ask the salon's owner to link it in Settings → Team.");
        page.ShouldContain("data-testid=\"my-day-back\" href=\"/admin\"");
        page.ShouldNotContain("data-testid=\"my-visit\"");
        page.ShouldNotContain("Olivia");

        // The menu does not offer a page that would only say this.
        page.ShouldNotContain("data-testid=\"nav-my-day\"");
        (await GetOkAsync(staff, "/admin")).ShouldNotContain("data-testid=\"bottom-my-day\"");
    }

    [Fact]
    public async Task A_link_the_owner_changes_applies_on_the_next_request_without_signing_out()
    {
        var sam = await factory.CreateUserAsync(_studio.Id, "sam@studio-20.test", Role.Staff, displayName: "Sam");
        await factory.CreateUserAsync(_studio.Id, "owner@studio-20.test", Role.Owner);
        using var owner = factory.ClientFor(HostA);
        (await IdentityTestClient.LoginAsync(owner, "owner@studio-20.test", IdentityTestClient.Password)).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        using var asSam = factory.ClientFor(HostA);
        (await IdentityTestClient.LoginAsync(asSam, "sam@studio-20.test", IdentityTestClient.Password)).StatusCode.ShouldBe(HttpStatusCode.Redirect);

        (await GetOkAsync(asSam, MyDayPath)).ShouldContain("data-testid=\"my-day-not-linked\"");

        await OwnerLinksAsync(owner, sam.Id, _day.Anna);
        (await GetOkAsync(asSam, MyDayPath)).ShouldContain("data-testid=\"my-day-person\">Anna Stylist<");

        await OwnerLinksAsync(owner, sam.Id, _day.Ben);
        var bens = await GetOkAsync(asSam, MyDayPath);
        bens.ShouldContain("data-testid=\"my-day-person\">Ben Barber<");
        bens.ShouldContain("data-testid=\"my-visit-client\">Noah Smith<");
        bens.ShouldNotContain("Olivia");

        await OwnerLinksAsync(owner, sam.Id, null);
        (await GetOkAsync(asSam, MyDayPath)).ShouldContain("data-testid=\"my-day-not-linked\"");
    }

    [Fact]
    public async Task An_owner_who_also_takes_bookings_gets_their_day_with_the_way_to_each_visit()
    {
        using var owner = await LinkedClientAsync(Role.Owner, "owner@studio-20.test", _day.Anna);

        var page = await GetOkAsync(owner, MyDayPath);

        page.ShouldContain("data-testid=\"my-visit-client\">Olivia Brown<");
        page.ShouldContain($"href=\"/admin/appointments/calendar/{_day.AnnasCut}\" data-testid=\"my-visit-link\"");
        // The card holds the details; this page still does not.
        page.ShouldNotContain(Phone);
        page.ShouldNotContain(Email);
        page.ShouldNotContain("£");
    }

    [Fact]
    public async Task Every_login_lands_on_the_dashboard_after_signing_in_linked_or_not()
    {
        await factory.CreateUserAsync(_studio.Id, "anna@studio-20.test", Role.Staff);
        await LinkAsync(_studio.Id, _day.Anna, "anna@studio-20.test");
        await factory.CreateUserAsync(_studio.Id, "nobody@studio-20.test", Role.Staff);
        await factory.CreateUserAsync(_studio.Id, "owner@studio-20.test", Role.Owner);
        await LinkAsync(_studio.Id, _day.Ben, "owner@studio-20.test");
        await factory.CreateUserAsync(_studio.Id, "desk@studio-20.test", Role.Receptionist);

        (await LandingAsync("anna@studio-20.test")).ShouldBe("/admin", "a linked Staff login starts on the dashboard too; My day is one tap away in the menu");
        (await LandingAsync("nobody@studio-20.test")).ShouldBe("/admin", "an unlinked one as well");
        (await LandingAsync("owner@studio-20.test")).ShouldBe("/admin", "other roles, linked or not");
        (await LandingAsync("desk@studio-20.test")).ShouldBe("/admin");
        (await LandingAsync("anna@studio-20.test", "/admin/products")).ShouldBe("/admin/products", "a safe return address is still followed");
        (await LandingAsync("anna@studio-20.test", "https://evil.example/")).ShouldBe("/admin", "an unsafe one is not");

        // Opening the sign-in page while signed in sends the person to the same place.
        using var anna = factory.ClientFor(HostA);
        (await IdentityTestClient.LoginAsync(anna, "anna@studio-20.test", IdentityTestClient.Password)).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await anna.GetAsync(new Uri(IdentityTestClient.LoginPath, UriKind.Relative))).Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe("/admin");
    }

    [Fact]
    public async Task Nobody_gets_in_without_signing_in()
    {
        using var anonymous = factory.ClientFor(HostA);
        var response = await anonymous.GetAsync(new Uri(MyDayPath, UriKind.Relative));
        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        response.Headers.Location.ShouldNotBeNull().AbsolutePath.ShouldBe("/account/login");
    }

    private async Task<string> LandingAsync(string email, string? returnUrl = null)
    {
        using var client = factory.ClientFor(HostA);
        var response = await IdentityTestClient.LoginAsync(client, email, IdentityTestClient.Password, returnUrl);
        response.StatusCode.ShouldBe(HttpStatusCode.Redirect, email);
        return response.Headers.Location.ShouldNotBeNull().OriginalString;
    }

    private async Task<HttpClient> LinkedClientAsync(Role role, string email, Guid staffMemberId)
    {
        await factory.CreateUserAsync(_studio.Id, email, role);
        await LinkAsync(_studio.Id, staffMemberId, email);
        var client = factory.ClientFor(HostA);
        (await IdentityTestClient.LoginAsync(client, email, IdentityTestClient.Password)).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        return client;
    }

    /// <summary>Straight to the column, as the owner's form would leave it: the tests of the form itself are elsewhere.</summary>
    private async Task LinkAsync(Guid tenantId, Guid staffMemberId, string email)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
        var userId = await db.Users.Where(u => u.Email == email).Select(u => u.Id).SingleAsync();
        await db.StaffMembers.Where(s => s.Id == staffMemberId).ExecuteUpdateAsync(s => s.SetProperty(m => m.UserId, userId));
    }

    private static async Task OwnerLinksAsync(HttpClient owner, Guid userId, Guid? staffMemberId)
    {
        var token = IdentityTestClient.AntiForgeryToken(await GetOkAsync(owner, "/admin/settings/team/new"));
        using var response = await owner.PostAsync(new Uri($"/admin/settings/team/{userId}", UriKind.Relative), new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["UserId"] = userId.ToString(),
            ["Role"] = "Staff",
            ["Password"] = string.Empty,
            ["IsActive"] = "true",
            ["StaffMemberId"] = staffMemberId?.ToString() ?? string.Empty,
            ["__RequestVerificationToken"] = token,
        }));
        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
    }

    private async Task<Guid> PersonAsync(Guid tenantId, string name)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
        var person = new StaffMember { DisplayName = name, CreatedAt = SystemClock.Instance.GetCurrentInstant() };
        db.StaffMembers.Add(person);
        await db.SaveChangesAsync();
        return person.Id;
    }

    /// <summary>
    /// Studio 20 in London. Anna works every day 9 to 5 and has a holiday next week; Ben works Saturdays 10 to 2 and
    /// has tomorrow off. Today: Anna cuts Olivia at 10:00 and colours her at 14:00 (confirmed), a cancelled cut of
    /// Olivia's at noon; Ben cuts Noah at 10:00. Anna also has a visit yesterday (completed) and tomorrow at 9:00.
    /// Olivia's card holds a phone number, an email address and a note; Anna's cut carries a note of its own.
    /// </summary>
    private async Task<Seeded> SeedAsync()
    {
        Guid anna, ben, cut, colour;
        await using (var scope = factory.CreateTenantScope(_studio.Id))
        {
            var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
            var now = SystemClock.Instance.GetCurrentInstant();
            var annaRow = new StaffMember { DisplayName = "Anna Stylist", Colour = "#7C3AED", SortOrder = 0, CreatedAt = now };
            var benRow = new StaffMember { DisplayName = "Ben Barber", Colour = "#0EA5E9", SortOrder = 1, CreatedAt = now };
            var cutRow = new Service { Name = "Cut", Duration = Duration.FromMinutes(30), Price = 20m, Currency = "GBP" };
            var colourRow = new Service { Name = "Colour", Duration = Duration.FromMinutes(90), Price = 60m, Currency = "GBP" };
            db.StaffMembers.AddRange(annaRow, benRow);
            db.Services.AddRange(cutRow, colourRow);
            foreach (var weekday in Enum.GetValues<IsoDayOfWeek>().Where(d => d != IsoDayOfWeek.None))
            {
                db.WorkingHours.Add(new WorkingHours { StaffMemberId = annaRow.Id, Day = weekday, Start = new LocalTime(9, 0), End = new LocalTime(17, 0) });
            }

            db.WorkingHours.Add(new WorkingHours { StaffMemberId = benRow.Id, Day = IsoDayOfWeek.Saturday, Start = new LocalTime(10, 0), End = new LocalTime(14, 0) });
            db.StaffTimeOff.Add(new StaffTimeOff { StaffMemberId = annaRow.Id, FromDate = Today.PlusDays(7), ToDate = Today.PlusDays(9), Reason = "Holiday", CreatedAt = now });
            db.StaffTimeOff.Add(new StaffTimeOff { StaffMemberId = benRow.Id, FromDate = Today.PlusDays(1), ToDate = Today.PlusDays(1), Reason = "Ben's day off", CreatedAt = now });
            await db.SaveChangesAsync();
            (anna, ben, cut, colour) = (annaRow.Id, benRow.Id, cutRow.Id, colourRow.Id);
        }

        var olivia = await VisitSeed.ClientAsync(factory, _studio.Id, "Olivia", "Brown", Phone, Email, ClientNote);
        var noah = await VisitSeed.ClientAsync(factory, _studio.Id, "Noah", "Smith", "+447700900456", "noah@example.com");

        var annasCut = await VisitAsync(olivia, anna, cut, At(Today, 10, 0), AppointmentStatus.Booked);
        await VisitAsync(olivia, anna, colour, At(Today, 14, 0), AppointmentStatus.Confirmed, 90, 60m);
        await VisitAsync(olivia, anna, cut, At(Today, 12, 0), AppointmentStatus.CancelledByClient);
        var bensVisit = await VisitAsync(noah, ben, cut, At(Today, 10, 0), AppointmentStatus.Booked);
        await VisitAsync(olivia, anna, cut, At(Today.PlusDays(-1), 11, 0), AppointmentStatus.Completed);
        await VisitAsync(olivia, anna, colour, At(Today.PlusDays(1), 9, 0), AppointmentStatus.Booked, 45, 40m);

        await using (var scope = factory.CreateTenantScope(_studio.Id))
        {
            await scope.ServiceProvider.GetRequiredService<SalonDbContext>().Appointments
                .Where(a => a.Id == annasCut)
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.Notes, VisitNote));
        }

        var benLogin = await factory.CreateUserAsync(_studio.Id, "ben@studio-20.test", Role.Staff);
        return new Seeded(anna, ben, benLogin.Id, annasCut, bensVisit);
    }

    private async Task<Guid> VisitAsync(Guid clientId, Guid staffId, Guid serviceId, Instant start, AppointmentStatus status, int minutes = 30, decimal price = 20m)
    {
        var id = await VisitSeed.AppointmentAsync(factory, _studio.Id, clientId, staffId, serviceId, start, AppointmentStatus.Booked, minutes, price);
        if (status != AppointmentStatus.Booked)
        {
            await using var scope = factory.CreateTenantScope(_studio.Id);
            await scope.ServiceProvider.GetRequiredService<SalonDbContext>().Appointments
                .Where(a => a.Id == id)
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.Status, status));
        }

        return id;
    }

    private static Instant At(LocalDate day, int hour, int minute) => London.AtLeniently(day.At(new LocalTime(hour, minute))).ToInstant();

    private static string Iso(LocalDate day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static async Task<string> GetOkAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(new Uri(path, UriKind.Relative));
        response.StatusCode.ShouldBe(HttpStatusCode.OK, path);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    [GeneratedRegex("<form[^>]*>")]
    private static partial Regex FormTag();

    private sealed record Seeded(Guid Anna, Guid Ben, Guid BenLogin, Guid AnnasCut, Guid BensVisit);
}