using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Npgsql;
using Salon.Core.Identity;
using Salon.Core.Staff;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Identity;

/// <summary>
/// A login belongs to a person (ADR 0125): the owner links a team login to one of the salon's active staff members on
/// "Add a login" and on the login's own page, the team list says whose login it is, one login belongs to at most one
/// person and one person to at most one login, turning a login off lets go of the person, and another salon's login or
/// person is refused as not found in both directions. Stored in <c>staff_members.user_id</c>.
/// </summary>
[Collection(SharedDatabase.Name)]
public class LoginBelongsToPersonTests(SalonWebApplicationFactory factory) : IAsyncLifetime
{
    private const string ListPath = "/admin/settings/team";
    private const string HostA = "studio-20.localhost";
    private const string HostB = "salon-pl.localhost";
    private const string OwnerEmail = "owner@studio-20.local";

    private Tenant _studio = null!;
    private Tenant _polish = null!;
    private Guid _anna;
    private Guid _ben;
    private Guid _gone;

    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        _studio = await factory.CreateTenantAsync("studio-20", name: "Studio 20");
        _polish = await factory.CreateTenantAsync("salon-pl", "pl-PL", "PLN", "Salon PL");
        await factory.CreateUserAsync(_studio.Id, OwnerEmail, Role.Owner, displayName: "Olivia Owner");
        _anna = await PersonAsync(_studio.Id, "Anna Stylist");
        _ben = await PersonAsync(_studio.Id, "Ben Barber");
        _gone = await PersonAsync(_studio.Id, "Gone Person", active: false);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task The_add_form_offers_nobody_and_each_active_person_and_links_the_new_login()
    {
        using var owner = await SignedInOwnerAsync();

        var form = await GetOkAsync(owner, $"{ListPath}/new");
        form.ShouldContain("This login belongs to");
        form.ShouldContain("name=\"StaffMemberId\"");
        form.ShouldContain("— nobody —");
        form.ShouldContain($"value=\"{_anna}\"");
        form.ShouldContain($"value=\"{_ben}\"");
        form.ShouldNotContain($"value=\"{_gone}\"", Case.Sensitive, "a person who has been turned off is not offered");

        var response = await PostCreateAsync(owner, "Anna Login", "anna@studio-20.local", "Staff", _anna);
        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);

        var anna = await UserIdAsync(_studio.Id, "anna@studio-20.local");
        (await LinkedUserAsync(_studio.Id, _anna)).ShouldBe(anna);
        (await LinkedUserAsync(_studio.Id, _ben)).ShouldBeNull();

        // The list says whose login it is; the owner's own login belongs to nobody and says nothing.
        var list = await GetOkAsync(owner, ListPath);
        list.ShouldContain("data-testid=\"team-login-person\"");
        list.ShouldContain("Belongs to Anna Stylist");
        list.Split("data-testid=\"team-login-person\"").Length.ShouldBe(2, "only one login is linked");
    }

    [Fact]
    public async Task A_login_added_for_nobody_stays_unlinked()
    {
        using var owner = await SignedInOwnerAsync();
        (await PostCreateAsync(owner, "Rita Reception", "rita@studio-20.local", "Receptionist", null)).StatusCode.ShouldBe(HttpStatusCode.Redirect);

        (await LinkedUserAsync(_studio.Id, _anna)).ShouldBeNull();
        (await LinkedUserAsync(_studio.Id, _ben)).ShouldBeNull();
        (await GetOkAsync(owner, ListPath)).ShouldNotContain("data-testid=\"team-login-person\"");
    }

    [Fact]
    public async Task The_edit_form_links_moves_and_clears_the_person()
    {
        var sam = await factory.CreateUserAsync(_studio.Id, "sam@studio-20.local", Role.Staff, displayName: "Sam");
        using var owner = await SignedInOwnerAsync();

        // Link to Anna: the form then shows Anna chosen.
        (await PostEditAsync(owner, sam.Id, "Staff", active: true, _anna)).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await LinkedUserAsync(_studio.Id, _anna)).ShouldBe(sam.Id);
        (await GetOkAsync(owner, $"{ListPath}/{sam.Id}")).ShouldContain($"value=\"{_anna}\" selected");

        // Move to Ben: Anna is let go in the same save, so one login never belongs to two people.
        (await PostEditAsync(owner, sam.Id, "Staff", active: true, _ben)).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await LinkedUserAsync(_studio.Id, _anna)).ShouldBeNull();
        (await LinkedUserAsync(_studio.Id, _ben)).ShouldBe(sam.Id);

        // Nobody: the link is gone.
        (await PostEditAsync(owner, sam.Id, "Staff", active: true, null)).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await LinkedUserAsync(_studio.Id, _ben)).ShouldBeNull();
        (await GetOkAsync(owner, ListPath)).ShouldNotContain("data-testid=\"team-login-person\"");
    }

    [Fact]
    public async Task A_person_who_already_has_a_login_is_not_given_a_second_one()
    {
        var sam = await factory.CreateUserAsync(_studio.Id, "sam@studio-20.local", Role.Staff, displayName: "Sam");
        var tia = await factory.CreateUserAsync(_studio.Id, "tia@studio-20.local", Role.Staff, displayName: "Tia");
        using var owner = await SignedInOwnerAsync();
        (await PostEditAsync(owner, sam.Id, "Staff", active: true, _anna)).StatusCode.ShouldBe(HttpStatusCode.Redirect);

        // The form names whose login Anna has already, and refuses a second.
        var form = await GetOkAsync(owner, $"{ListPath}/{tia.Id}");
        form.ShouldContain("Anna Stylist (Sam's login)");

        var refused = await PostEditAsync(owner, tia.Id, "Staff", active: true, _anna);
        refused.StatusCode.ShouldBe(HttpStatusCode.OK);
        WebUtility.HtmlDecode(await refused.Content.ReadAsStringAsync()).ShouldContain("Anna Stylist already has a login: Sam. Unlink it there first.");
        (await LinkedUserAsync(_studio.Id, _anna)).ShouldBe(sam.Id, "the first link stands");

        // The same on a new login: refused, and nothing is created.
        var created = await PostCreateAsync(owner, "Ula", "ula@studio-20.local", "Staff", _anna);
        created.StatusCode.ShouldBe(HttpStatusCode.OK);
        WebUtility.HtmlDecode(await created.Content.ReadAsStringAsync()).ShouldContain("Anna Stylist already has a login: Sam. Unlink it there first.");
        (await UserExistsAsync(_studio.Id, "ula@studio-20.local")).ShouldBeFalse();
    }

    [Fact]
    public async Task The_database_holds_one_person_per_login_too()
    {
        var sam = await factory.CreateUserAsync(_studio.Id, "sam@studio-20.local", Role.Staff, displayName: "Sam");
        await using var scope = factory.CreateTenantScope(_studio.Id);
        var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
        await db.StaffMembers.Where(s => s.Id == _anna).ExecuteUpdateAsync(s => s.SetProperty(m => m.UserId, sam.Id));

        // A second person with the same login is refused by the unique index, whatever code path writes it.
        var refused = await Should.ThrowAsync<PostgresException>(() => db.StaffMembers.Where(s => s.Id == _ben).ExecuteUpdateAsync(s => s.SetProperty(m => m.UserId, sam.Id)));
        refused.SqlState.ShouldBe(PostgresErrorCodes.UniqueViolation);
        (await LinkedUserAsync(_studio.Id, _ben)).ShouldBeNull();
    }

    [Fact]
    public async Task Turning_a_login_off_lets_go_of_the_person_and_turning_it_on_does_not_bring_it_back()
    {
        var sam = await factory.CreateUserAsync(_studio.Id, "sam@studio-20.local", Role.Staff, displayName: "Sam");
        using var owner = await SignedInOwnerAsync();
        (await PostEditAsync(owner, sam.Id, "Staff", active: true, _anna)).StatusCode.ShouldBe(HttpStatusCode.Redirect);

        // Off, even with Anna still chosen on the form: the link goes with it.
        (await PostEditAsync(owner, sam.Id, "Staff", active: false, _anna)).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await LinkedUserAsync(_studio.Id, _anna)).ShouldBeNull();

        // Anna is free for a new login straight away.
        (await PostCreateAsync(owner, "Anna New", "anna@studio-20.local", "Staff", _anna)).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await LinkedUserAsync(_studio.Id, _anna)).ShouldBe(await UserIdAsync(_studio.Id, "anna@studio-20.local"));

        // Back on with nobody chosen: still nobody.
        (await PostEditAsync(owner, sam.Id, "Staff", active: true, null)).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await GetOkAsync(owner, $"{ListPath}/{sam.Id}")).ShouldContain("<option value=\"\" selected");
    }

    [Fact]
    public async Task A_person_turned_off_is_refused_as_not_found()
    {
        var sam = await factory.CreateUserAsync(_studio.Id, "sam@studio-20.local", Role.Staff, displayName: "Sam");
        using var owner = await SignedInOwnerAsync();
        (await PostEditAsync(owner, sam.Id, "Staff", active: true, _gone)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await LinkedUserAsync(_studio.Id, _gone)).ShouldBeNull();
    }

    [Fact]
    public async Task Another_salons_person_or_login_is_refused_as_not_found_both_ways()
    {
        var theirPerson = await PersonAsync(_polish.Id, "Kasia");
        var theirLogin = await factory.CreateUserAsync(_polish.Id, "kasia@salon-pl.local", Role.Staff, displayName: "Kasia");
        var sam = await factory.CreateUserAsync(_studio.Id, "sam@studio-20.local", Role.Staff, displayName: "Sam");

        // Salon A's owner names salon B's person, on a new login and on an existing one: not found, nothing written.
        using var owner = await SignedInOwnerAsync();
        (await PostCreateAsync(owner, "Ula", "ula@studio-20.local", "Staff", theirPerson)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await UserExistsAsync(_studio.Id, "ula@studio-20.local")).ShouldBeFalse();
        (await PostEditAsync(owner, sam.Id, "Manager", active: true, theirPerson)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await LinkedUserAsync(_polish.Id, theirPerson)).ShouldBeNull();
        (await RoleAsync(_studio.Id, sam.Id)).ShouldBe(Role.Staff, "a refused link changes nothing else either");

        // Salon A's owner names salon B's login with salon A's own person: not found.
        (await PostEditAsync(owner, theirLogin.Id, "Staff", active: true, _anna)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await LinkedUserAsync(_studio.Id, _anna)).ShouldBeNull();

        // And the other way round: salon B's owner cannot reach salon A's person or login.
        await factory.CreateUserAsync(_polish.Id, "owner@salon-pl.local", Role.Owner);
        using var ownerB = factory.ClientFor(HostB);
        (await IdentityTestClient.LoginAsync(ownerB, "owner@salon-pl.local", IdentityTestClient.Password)).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await PostEditAsync(ownerB, theirLogin.Id, "Staff", active: true, _anna)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await PostEditAsync(ownerB, sam.Id, "Staff", active: true, theirPerson)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await LinkedUserAsync(_studio.Id, _anna)).ShouldBeNull();
        (await LinkedUserAsync(_polish.Id, theirPerson)).ShouldBeNull();
    }

    [Fact]
    public async Task Linking_needs_the_anti_forgery_token_and_the_owner()
    {
        var sam = await factory.CreateUserAsync(_studio.Id, "sam@studio-20.local", Role.Staff, displayName: "Sam");
        using var owner = await SignedInOwnerAsync();
        var bare = await owner.PostAsync(new Uri($"{ListPath}/{sam.Id}", UriKind.Relative), new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Role"] = "Staff",
            ["IsActive"] = "true",
            ["StaffMemberId"] = _anna.ToString(),
        }));
        bare.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await LinkedUserAsync(_studio.Id, _anna)).ShouldBeNull();

        // A manager may not open the page that links, let alone post to it.
        using var manager = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Manager, "manager@studio-20.test");
        (await manager.GetAsync(new Uri($"{ListPath}/{sam.Id}", UriKind.Relative))).Headers.Location.ShouldNotBeNull().AbsolutePath.ShouldBe("/account/denied");
    }

    private async Task<HttpClient> SignedInOwnerAsync()
    {
        var client = factory.ClientFor(HostA);
        (await IdentityTestClient.LoginAsync(client, OwnerEmail, IdentityTestClient.Password)).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        return client;
    }

    private async Task<Guid> PersonAsync(Guid tenantId, string name, bool active = true)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
        var person = new StaffMember { DisplayName = name, IsActive = active, CreatedAt = SystemClock.Instance.GetCurrentInstant() };
        db.StaffMembers.Add(person);
        await db.SaveChangesAsync();
        return person.Id;
    }

    private async Task<Guid?> LinkedUserAsync(Guid tenantId, Guid staffMemberId)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        return await scope.ServiceProvider.GetRequiredService<SalonDbContext>().StaffMembers.AsNoTracking()
            .Where(s => s.Id == staffMemberId).Select(s => s.UserId).SingleAsync();
    }

    private async Task<Guid> UserIdAsync(Guid tenantId, string email)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        return await scope.ServiceProvider.GetRequiredService<SalonDbContext>().Users.AsNoTracking().Where(u => u.Email == email).Select(u => u.Id).SingleAsync();
    }

    private async Task<bool> UserExistsAsync(Guid tenantId, string email)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        return await scope.ServiceProvider.GetRequiredService<SalonDbContext>().Users.AsNoTracking().AnyAsync(u => u.Email == email);
    }

    private async Task<Role> RoleAsync(Guid tenantId, Guid userId)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        return await scope.ServiceProvider.GetRequiredService<SalonDbContext>().Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.Role).SingleAsync();
    }

    private static async Task<HttpResponseMessage> PostCreateAsync(HttpClient client, string name, string email, string role, Guid? staffMemberId)
        => await client.PostAsync(new Uri($"{ListPath}/new", UriKind.Relative), await FormAsync(client, $"{ListPath}/new", new()
        {
            ["DisplayName"] = name,
            ["Email"] = email,
            ["Role"] = role,
            ["Password"] = "Starting-pass-9",
            ["StaffMemberId"] = staffMemberId?.ToString() ?? string.Empty,
        }));

    /// <summary>The token comes from the new-login page: the edit page of another salon's id would 404 before the POST could.</summary>
    private static async Task<HttpResponseMessage> PostEditAsync(HttpClient client, Guid userId, string role, bool active, Guid? staffMemberId)
        => await client.PostAsync(new Uri($"{ListPath}/{userId}", UriKind.Relative), await FormAsync(client, $"{ListPath}/new", new()
        {
            ["UserId"] = userId.ToString(),
            ["Role"] = role,
            ["Password"] = string.Empty,
            ["IsActive"] = active ? "true" : "false",
            ["StaffMemberId"] = staffMemberId?.ToString() ?? string.Empty,
        }));

    private static async Task<FormUrlEncodedContent> FormAsync(HttpClient client, string tokenPath, Dictionary<string, string> fields)
    {
        fields["__RequestVerificationToken"] = IdentityTestClient.AntiForgeryToken(await GetOkAsync(client, tokenPath));
        return new FormUrlEncodedContent(fields);
    }

    private static async Task<string> GetOkAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(new Uri(path, UriKind.Relative));
        response.StatusCode.ShouldBe(HttpStatusCode.OK, path);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }
}