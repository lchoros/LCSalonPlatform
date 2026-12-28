using System.Net;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Salon.Core.Appointments;
using Salon.Core.Identity;
using Salon.Core.Staff;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Services.Appointments;
using Salon.Tests.Integration.Clients;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Staff;

/// <summary>
/// Somebody leaves the team (ADR 0162): making a person inactive goes through one page that shows their login and the
/// visits still booked with them. Confirming makes them inactive and, when the owner leaves the box ticked, switches the
/// login off under the rules of the team page. Nothing booked is cancelled or moved, and the person's page keeps saying
/// what is left.
/// </summary>
[Collection(SharedDatabase.Name)]
public class LeaveTeamTests(SalonWebApplicationFactory factory) : IAsyncLifetime
{
    private const string HostA = "studio-20.localhost";
    private const string HostB = "salon-pl.localhost";
    private const string OwnerEmail = "olivia@studio-20.test";
    private const string AnnaEmail = "anna@studio-20.test";
    private const string MyDayPath = "/admin/my-day";

    private static readonly DateTimeZone London = DateTimeZoneProviders.Tzdb["Europe/London"];
    private static readonly Instant Now = SystemClock.Instance.GetCurrentInstant();
    private static readonly LocalDate Today = Now.InZone(London).Date;

    private Tenant _studio = null!;
    private User _owner = null!;
    private User _annaLogin = null!;
    private Guid _anna;
    private Guid _cut;
    private Guid _noah;

    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        _studio = await factory.CreateTenantAsync("studio-20", name: "Studio 20");
        _owner = await factory.CreateUserAsync(_studio.Id, OwnerEmail, Role.Owner, displayName: "Olivia Owner");
        _annaLogin = await factory.CreateUserAsync(_studio.Id, AnnaEmail, Role.Staff, displayName: "Anna's login");
        (_anna, _cut) = await VisitSeed.SalonAsync(factory, _studio.Id);
        _noah = await VisitSeed.ClientAsync(factory, _studio.Id, "Noah", "Smith", "+447700900456");
        await LinkAsync(_studio.Id, _anna, _annaLogin.Id);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Unticking_still_works_here_saves_the_details_and_leads_to_the_page_first()
    {
        using var owner = await SignInAsync(OwnerEmail);

        using var response = await PostAsync(owner, EditPath(_anna), EditPath(_anna), new()
        {
            ["DisplayName"] = "Anna Kowalska",
            ["Colour"] = "#1D4ED8",
            ["IsBookable"] = "true",
            ["IsActive"] = "false",
        });

        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        response.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe(LeavingPath(_anna));
        var person = await PersonAsync(_anna);
        person.DisplayName.ShouldBe("Anna Kowalska");
        person.IsActive.ShouldBeTrue("nothing happens to the person before the page is confirmed");
        var page = await GetOkAsync(owner, LeavingPath(_anna));
        page.ShouldContain("“Anna Kowalska” still works here until you confirm below.");
    }

    [Fact]
    public async Task The_page_shows_the_login_and_only_the_visits_still_to_come_in_the_salons_time()
    {
        var first = await VisitAsync(At(Today.PlusDays(2), 14, 30), AppointmentStatus.Confirmed);
        await VisitAsync(At(Today.PlusDays(200), 9, 0), AppointmentStatus.Booked);
        var inTheChair = await VisitAsync(Now.Minus(Duration.FromMinutes(10)), AppointmentStatus.Arrived);
        var over = await VisitAsync(Now.Minus(Duration.FromHours(3)), AppointmentStatus.Booked);
        var cancelled = await VisitAsync(At(Today.PlusDays(3), 9, 0), AppointmentStatus.CancelledByClient);
        var bens = await VisitAsync(At(Today.PlusDays(2), 14, 30), AppointmentStatus.Booked, await NewPersonAsync(_studio.Id, "Ben Barber"));
        using var owner = await SignInAsync(OwnerEmail);

        var page = await GetOkAsync(owner, LeavingPath(_anna));

        page.ShouldContain("data-testid=\"leaving-login-name\">Anna's login<");
        page.ShouldContain("data-testid=\"leaving-login-role\">Staff<");
        page.ShouldContain("data-testid=\"leaving-login-state\">On<");
        Regex.IsMatch(page, $"<input[^>]*name=\"SwitchOffLogin\"[^>]*value=\"{_annaLogin.Id}\"[^>]*checked").ShouldBeTrue("ticked by default for the owner");
        page.ShouldContain("3 visits are still booked with Anna.");
        Regex.Count(page, "data-testid=\"leaving-visit\"").ShouldBe(3);
        page.ShouldContain($"href=\"/admin/appointments/calendar/{first}\"");
        page.ShouldContain($"href=\"/admin/appointments/calendar/{inTheChair}\"");
        page.ShouldContain(", 14:30<");
        page.ShouldContain("Noah Smith");
        page.ShouldContain(">Cut<");
        foreach (var other in new[] { over, cancelled, bens })
        {
            page.ShouldNotContain(other.ToString());
        }
    }

    [Fact]
    public async Task A_long_list_is_cut_but_the_count_is_whole()
    {
        for (var i = 1; i <= 23; i++)
        {
            await VisitAsync(At(Today.PlusDays(i), 10, 0), AppointmentStatus.Booked);
        }

        using var owner = await SignInAsync(OwnerEmail);
        var page = await GetOkAsync(owner, LeavingPath(_anna));

        page.ShouldContain("23 visits are still booked with Anna.");
        Regex.Count(page, "data-testid=\"leaving-visit\"").ShouldBe(20);
        page.ShouldContain("And 3 more after these.");
    }

    [Fact]
    public async Task Confirming_makes_them_inactive_and_switches_the_login_off_everywhere_but_leaves_the_visits()
    {
        var visit = await VisitAsync(At(Today.PlusDays(2), 14, 30), AppointmentStatus.Booked);
        using var asAnna = await SignInAsync(AnnaEmail);
        using var owner = await SignInAsync(OwnerEmail);

        using var response = await LeaveAsync(owner, _anna, _annaLogin.Id);

        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        response.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe("/admin/staff");
        var person = await PersonAsync(_anna);
        person.IsActive.ShouldBeFalse();
        person.UserId.ShouldBeNull("a login that is off belongs to nobody (ADR 0125)");
        (await LoginAsync(_annaLogin.Id)).IsActive.ShouldBeFalse();

        // Signed out where she was signed in, and the password no longer opens anything.
        using var next = await asAnna.GetAsync(new Uri(MyDayPath, UriKind.Relative));
        next.Headers.Location.ShouldNotBeNull().AbsolutePath.ShouldBe("/account/login");
        using var fresh = factory.ClientFor(HostA);
        (await IdentityTestClient.LoginAsync(fresh, AnnaEmail, IdentityTestClient.Password)).StatusCode.ShouldBe(HttpStatusCode.OK, "refused like a wrong password");

        var kept = (await VisitSeed.AppointmentsOfAsync(factory, _studio.Id, _noah)).ShouldHaveSingleItem();
        kept.Id.ShouldBe(visit);
        kept.Status.ShouldBe(AppointmentStatus.Booked);
        kept.StaffMemberId.ShouldBe(_anna);

        var list = await GetOkAsync(owner, "/admin/staff");
        list.ShouldContain("“Anna” no longer works here.");
        list.ShouldContain("Their login is off.");
        list.ShouldContain("1 visit is still booked with Anna.");
    }

    [Fact]
    public async Task The_persons_page_keeps_the_warning_until_nothing_is_left()
    {
        var visit = await VisitAsync(At(Today.PlusDays(2), 14, 30), AppointmentStatus.Booked);
        using var owner = await SignInAsync(OwnerEmail);
        (await GetOkAsync(owner, EditPath(_anna))).ShouldNotContain("data-testid=\"leaving-note\"", customMessage: "still works here: nothing to warn about");

        // The box was unticked: the login stays on, and the page says that too.
        (await LeaveAsync(owner, _anna, null)).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await LoginAsync(_annaLogin.Id)).IsActive.ShouldBeTrue();
        var page = await GetOkAsync(owner, EditPath(_anna));
        page.ShouldContain("data-testid=\"leaving-note\"");
        page.ShouldContain("1 visit is still booked with Anna.");
        page.ShouldContain("Their login is still on.");
        page.ShouldContain($"href=\"{LeavingPath(_anna)}\"");

        // Later, from the same page, only the login is left to do.
        (await GetOkAsync(owner, LeavingPath(_anna))).ShouldContain("no longer works here");
        (await LeaveAsync(owner, _anna, _annaLogin.Id)).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await LoginAsync(_annaLogin.Id)).IsActive.ShouldBeFalse();
        page = await GetOkAsync(owner, EditPath(_anna));
        page.ShouldContain("1 visit is still booked with Anna.");
        page.ShouldNotContain("Their login is still on.");

        await using (var scope = factory.CreateTenantScope(_studio.Id))
        {
            await scope.ServiceProvider.GetRequiredService<IBookingService>().CancelAsync(visit, byClient: false, reason: null);
        }

        (await GetOkAsync(owner, EditPath(_anna))).ShouldNotContain("data-testid=\"leaving-note\"");
    }

    [Fact]
    public async Task The_last_owners_login_stays_on_whatever_is_posted()
    {
        await LinkAsync(_studio.Id, _anna, _owner.Id);
        using var owner = await SignInAsync(OwnerEmail);

        var page = await GetOkAsync(owner, LeavingPath(_anna));
        page.ShouldContain("data-testid=\"leaving-last-owner\"");
        page.ShouldNotContain("name=\"SwitchOffLogin\"");

        using var forged = await LeaveAsync(owner, _anna, _owner.Id);
        forged.StatusCode.ShouldBe(HttpStatusCode.OK);
        WebUtility.HtmlDecode(await forged.Content.ReadAsStringAsync()).ShouldContain("data-testid=\"leaving-problem\"");
        (await LoginAsync(_owner.Id)).IsActive.ShouldBeTrue();
        (await PersonAsync(_anna)).IsActive.ShouldBeTrue("a refused request changes nothing");

        // An owner who stops taking clients may still be made inactive; they go on signing in.
        (await LeaveAsync(owner, _anna, null)).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await PersonAsync(_anna)).IsActive.ShouldBeFalse();
        (await GetOkAsync(owner, "/admin/staff")).ShouldContain("“Anna” no longer works here.");
    }

    [Fact]
    public async Task Ones_own_login_is_offered_but_not_ticked()
    {
        await factory.CreateUserAsync(_studio.Id, "second@studio-20.test", Role.Owner, displayName: "Second Owner");
        await LinkAsync(_studio.Id, _anna, _owner.Id);
        using var owner = await SignInAsync(OwnerEmail);

        var page = await GetOkAsync(owner, LeavingPath(_anna));

        page.ShouldContain("name=\"SwitchOffLogin\"");
        Regex.IsMatch(page, "<input[^>]*name=\"SwitchOffLogin\"[^>]*checked").ShouldBeFalse();
        page.ShouldContain("data-testid=\"leaving-own-login\"");
    }

    [Fact]
    public async Task A_manager_makes_them_inactive_reads_who_can_switch_the_login_off_and_cannot_do_it()
    {
        await factory.CreateUserAsync(_studio.Id, "mia@studio-20.test", Role.Manager);
        using var manager = await SignInAsync("mia@studio-20.test");

        var page = await GetOkAsync(manager, LeavingPath(_anna));
        page.ShouldContain("data-testid=\"leaving-login-state\">On<");
        page.ShouldContain("Only an owner can switch it off: Olivia Owner.");
        page.ShouldNotContain("name=\"SwitchOffLogin\"");

        using var forged = await LeaveAsync(manager, _anna, _annaLogin.Id);
        forged.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        forged.Headers.Location.ShouldNotBeNull().AbsolutePath.ShouldBe("/account/denied");
        (await LoginAsync(_annaLogin.Id)).IsActive.ShouldBeTrue();
        (await PersonAsync(_anna)).IsActive.ShouldBeTrue("the refused request made nobody inactive either");

        (await LeaveAsync(manager, _anna, null)).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await PersonAsync(_anna)).IsActive.ShouldBeFalse();
        (await LoginAsync(_annaLogin.Id)).IsActive.ShouldBeTrue();
    }

    [Fact]
    public async Task Only_the_login_shown_on_the_page_can_be_switched_off()
    {
        var rita = await factory.CreateUserAsync(_studio.Id, "rita@studio-20.test", Role.Receptionist, displayName: "Rita Reception");
        using var owner = await SignInAsync(OwnerEmail);

        using var response = await LeaveAsync(owner, _anna, rita.Id);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync()).ShouldContain("data-testid=\"leaving-problem\"");
        (await LoginAsync(rita.Id)).IsActive.ShouldBeTrue();
        (await PersonAsync(_anna)).IsActive.ShouldBeTrue();
    }

    [Fact]
    public async Task Without_the_right_to_edit_staff_neither_the_page_nor_the_post_opens()
    {
        await factory.CreateUserAsync(_studio.Id, "rita@studio-20.test", Role.Receptionist);
        using var reception = await SignInAsync("rita@studio-20.test");

        using var page = await reception.GetAsync(new Uri(LeavingPath(_anna), UriKind.Relative));
        page.Headers.Location.ShouldNotBeNull().AbsolutePath.ShouldBe("/account/denied");
        using var posted = await PostAsync(reception, LeavingPath(_anna), "/admin", []);
        posted.Headers.Location.ShouldNotBeNull().AbsolutePath.ShouldBe("/account/denied");

        using var anonymous = factory.ClientFor(HostA);
        using var asked = await anonymous.GetAsync(new Uri(LeavingPath(_anna), UriKind.Relative));
        asked.Headers.Location.ShouldNotBeNull().AbsolutePath.ShouldBe("/account/login");

        using var owner = await SignInAsync(OwnerEmail);
        using var noToken = await owner.PostAsync(new Uri(LeavingPath(_anna), UriKind.Relative), new FormUrlEncodedContent([]));
        noToken.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        (await PersonAsync(_anna)).IsActive.ShouldBeTrue();
    }

    [Fact]
    public async Task Another_salons_person_is_not_found_and_its_login_is_never_touched()
    {
        var polish = await factory.CreateTenantAsync("salon-pl", "pl-PL", "PLN", "Salon PL");
        var theirOwner = await factory.CreateUserAsync(polish.Id, "ola@salon-pl.test", Role.Owner);
        await factory.CreateUserAsync(polish.Id, "ewa@salon-pl.test", Role.Owner);
        var kasia = await NewPersonAsync(polish.Id, "Kasia");
        await LinkAsync(polish.Id, kasia, theirOwner.Id);
        using var owner = await SignInAsync(OwnerEmail);

        using var page = await owner.GetAsync(new Uri(LeavingPath(kasia), UriKind.Relative));
        page.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        using var posted = await PostAsync(owner, LeavingPath(kasia), LeavingPath(_anna), new() { ["SwitchOffLogin"] = theirOwner.Id.ToString() });
        posted.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        using var mixed = await LeaveAsync(owner, _anna, theirOwner.Id);
        mixed.StatusCode.ShouldBe(HttpStatusCode.OK, "their login on our person is not the login shown");

        await using (var scope = factory.CreateTenantScope(polish.Id))
        {
            var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
            (await db.StaffMembers.SingleAsync(s => s.Id == kasia)).IsActive.ShouldBeTrue();
            (await db.Users.SingleAsync(u => u.Id == theirOwner.Id)).IsActive.ShouldBeTrue();
        }

        // The page itself reads in their language on their own host.
        using var theirs = factory.ClientFor(HostB);
        (await IdentityTestClient.LoginAsync(theirs, "ola@salon-pl.test", IdentityTestClient.Password)).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await GetOkAsync(theirs, LeavingPath(kasia))).ShouldContain("Kasia odchodzi z zespołu");
    }

    [Fact]
    public async Task A_client_waiting_for_them_by_name_is_counted_on_the_page()
    {
        await using (var scope = factory.CreateTenantScope(_studio.Id))
        {
            (await scope.ServiceProvider.GetRequiredService<IWaitlistService>()
                .AddAsync(new WaitlistRequest(_noah, _cut, _anna, null, null, null), null)).ShouldBe(WaitlistAddOutcome.Added);
        }

        using var owner = await SignInAsync(OwnerEmail);
        var page = await GetOkAsync(owner, LeavingPath(_anna));

        page.ShouldContain("1 client on the waiting list asked for Anna");
        page.ShouldContain("href=\"/admin/appointments/waitlist\"");
    }

    private static string EditPath(Guid id) => $"/admin/staff/{id}/edit";

    private static string LeavingPath(Guid id) => $"/admin/staff/{id}/leaving";

    private static Instant At(LocalDate day, int hour, int minute) => London.AtLeniently(day.At(new LocalTime(hour, minute))).ToInstant();

    private Task<Guid> VisitAsync(Instant start, AppointmentStatus status, Guid? staffId = null)
        => VisitSeed.AppointmentAsync(factory, _studio.Id, _noah, staffId ?? _anna, _cut, start, status);

    private async Task<HttpClient> SignInAsync(string email)
    {
        var client = factory.ClientFor(HostA);
        (await IdentityTestClient.LoginAsync(client, email, IdentityTestClient.Password)).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        return client;
    }

    private static Task<HttpResponseMessage> LeaveAsync(HttpClient client, Guid staffId, Guid? switchOffLogin)
        => PostAsync(client, LeavingPath(staffId), LeavingPath(staffId), switchOffLogin is { } login ? new() { ["SwitchOffLogin"] = login.ToString() } : []);

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string path, string tokenPath, Dictionary<string, string> fields)
    {
        fields["__RequestVerificationToken"] = IdentityTestClient.AntiForgeryToken(await GetOkAsync(client, tokenPath));
        return await client.PostAsync(new Uri(path, UriKind.Relative), new FormUrlEncodedContent(fields));
    }

    private static async Task<string> GetOkAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(new Uri(path, UriKind.Relative));
        response.StatusCode.ShouldBe(HttpStatusCode.OK, path);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    private async Task<Guid> NewPersonAsync(Guid tenantId, string name)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
        var person = new StaffMember { DisplayName = name, CreatedAt = Now };
        db.StaffMembers.Add(person);
        await db.SaveChangesAsync();
        return person.Id;
    }

    /// <summary>Straight to the column, as the owner's form would leave it.</summary>
    private async Task LinkAsync(Guid tenantId, Guid staffId, Guid userId)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        await scope.ServiceProvider.GetRequiredService<SalonDbContext>().StaffMembers
            .Where(s => s.Id == staffId)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.UserId, userId));
    }

    private async Task<StaffMember> PersonAsync(Guid id)
    {
        await using var scope = factory.CreateTenantScope(_studio.Id);
        return await scope.ServiceProvider.GetRequiredService<SalonDbContext>().StaffMembers.AsNoTracking().SingleAsync(s => s.Id == id);
    }

    private async Task<User> LoginAsync(Guid id)
    {
        await using var scope = factory.CreateTenantScope(_studio.Id);
        return await scope.ServiceProvider.GetRequiredService<SalonDbContext>().Users.AsNoTracking().SingleAsync(u => u.Id == id);
    }
}
