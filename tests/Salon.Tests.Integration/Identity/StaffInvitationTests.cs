using System.Net;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Salon.Core.Identity;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Services.Identity;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Identity;

/// <summary>
/// A team member invited by email (ADR 0148): the owner leaves the starting password empty, the person gets a link that
/// works once for seven days and chooses their own password. The link opens nothing once the login has been used, turned
/// off or given a password another way, nor at another salon. The owner sees who has not come in yet and can send again.
/// </summary>
[Collection(SharedDatabase.Name)]
public partial class StaffInvitationTests(SalonWebApplicationFactory factory) : IAsyncLifetime
{
    private const string ListPath = "/admin/settings/team";
    private const string OwnerEmail = "owner@invite-a.test";
    private const string RitaEmail = "rita@invite-a.test";
    private const string RitasPassword = "My-own-choice-9";
    private const string FormMark = "data-testid=\"reset-form\"";
    private const string DeadMark = "data-testid=\"reset-link-dead\"";

    private Tenant _salon = null!;
    private Tenant _other = null!;

    private string Host => $"{_salon.Slug}.localhost";

    private RecordingEmailSender Emails => factory.Services.GetRequiredService<RecordingEmailSender>();

    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        Emails.Clear();
        _salon = await factory.CreateTenantAsync("invite-a", name: "Studio 20");
        _other = await factory.CreateTenantAsync("invite-b");
        await factory.CreateUserAsync(_salon.Id, OwnerEmail, Role.Owner);
    }

    public Task DisposeAsync()
    {
        Emails.Clear();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task A_login_added_without_a_password_is_invited_and_the_person_chooses_their_own()
    {
        using var owner = await OwnerAsync();
        var list = await AddAsync(owner);
        list.ShouldContain("We’ve emailed Rita Reception a link to choose their password.");
        list.ShouldContain("data-testid=\"team-login-invited\"");

        var email = Emails.Messages.ShouldHaveSingleItem();
        email.To.ShouldBe(RitaEmail);
        email.Subject.ShouldContain("Studio 20");
        var path = LinkPath(email.TextBody);

        // Opening it uses nothing; it is a welcome, not a "new password".
        using var rita = factory.ClientFor(Host);
        (await PageAsync(rita, path)).ShouldContain("Choose your password");
        var form = await PageAsync(rita, path);
        form.ShouldContain(FormMark);

        using (var set = await SetAsync(rita, form, RitasPassword))
        {
            set.StatusCode.ShouldBe(HttpStatusCode.Redirect);
            (await PageAsync(rita, set.Headers.Location!.OriginalString)).ShouldContain("data-testid=\"password-changed\"");
        }

        (await IdentityTestClient.LoginAsync(rita, RitaEmail, RitasPassword)).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await rita.GetAsync(new Uri("/admin/appointments", UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.OK);

        (await PageAsync(factory.ClientFor(Host), path)).ShouldContain(DeadMark, customMessage: "the link works once");
        (await PageAsync(owner, ListPath)).ShouldNotContain("data-testid=\"team-login-invited\"");
    }

    [Fact]
    public async Task A_starting_password_still_works_as_before_and_sends_nothing()
    {
        using var owner = await OwnerAsync();
        (await AddAsync(owner, password: "Front-desk-9")).ShouldContain("Rita Reception can sign in now.");

        Emails.Messages.ShouldBeEmpty();
        (await IdentityTestClient.LoginAsync(factory.ClientFor(Host), RitaEmail, "Front-desk-9")).StatusCode.ShouldBe(HttpStatusCode.Redirect);
    }

    [Fact]
    public async Task A_link_a_week_old_opens_nothing_and_the_owner_can_send_a_new_one()
    {
        using var owner = await OwnerAsync();
        await AddAsync(owner);
        var old = LinkPath(Emails.Messages.Single().TextBody);
        await InSalonAsync(async services =>
        {
            var db = services.GetRequiredService<SalonDbContext>();
            var link = await db.StaffLoginLinks.SingleAsync();
            (link.ExpiresAt - link.CreatedAt).ShouldBe(Duration.FromDays(7));
            link.ExpiresAt = SystemClock.Instance.GetCurrentInstant() - Duration.FromSeconds(1);
            await db.SaveChangesAsync();
        });

        (await PageAsync(factory.ClientFor(Host), old)).ShouldContain(DeadMark);
        (await PageAsync(owner, ListPath)).ShouldContain("data-testid=\"team-login-invite-expired\"");

        (await InviteAsync(owner, await IdOfAsync(RitaEmail))).ShouldContain("We’ve emailed Rita Reception a link");
        (await PageAsync(factory.ClientFor(Host), LinkPath(Emails.Messages[^1].TextBody))).ShouldContain(FormMark);
    }

    [Fact]
    public async Task Sending_again_takes_back_the_earlier_link()
    {
        using var owner = await OwnerAsync();
        await AddAsync(owner);
        await InviteAsync(owner, await IdOfAsync(RitaEmail));

        Emails.Messages.Count.ShouldBe(2);
        (await PageAsync(factory.ClientFor(Host), LinkPath(Emails.Messages[0].TextBody))).ShouldContain(DeadMark);
        (await PageAsync(factory.ClientFor(Host), LinkPath(Emails.Messages[1].TextBody))).ShouldContain(FormMark);
    }

    [Fact]
    public async Task At_most_three_invitations_an_hour_go_to_one_person()
    {
        using var owner = await OwnerAsync();
        await AddAsync(owner);
        var id = await IdOfAsync(RitaEmail);
        await InviteAsync(owner, id);
        await InviteAsync(owner, id);

        (await InviteAsync(owner, id)).ShouldContain("data-testid=\"team-problem\"");

        Emails.Messages.Count.ShouldBe(3);
        (await PageAsync(factory.ClientFor(Host), LinkPath(Emails.Messages[2].TextBody))).ShouldContain(FormMark, customMessage: "a refused send leaves the last link working");
    }

    [Fact]
    public async Task When_the_email_cannot_be_sent_the_login_stays_and_the_owner_is_told()
    {
        using var owner = await OwnerAsync();
        Emails.Fail = true;
        var list = await AddAsync(owner);

        list.ShouldContain("data-testid=\"team-problem\"");
        list.ShouldContain(RitaEmail);
        list.ShouldNotContain("data-testid=\"team-login-invited\"");

        Emails.Fail = false;
        (await InviteAsync(owner, await IdOfAsync(RitaEmail))).ShouldContain("We’ve emailed Rita Reception a link");
    }

    [Theory]
    [InlineData("used")]
    [InlineData("off")]
    [InlineData("off and on again")]
    [InlineData("password set by the owner")]
    public async Task The_link_opens_nothing_once_the_login_was_used_turned_off_or_given_a_password(string what)
    {
        using var owner = await OwnerAsync();
        await AddAsync(owner);
        var path = LinkPath(Emails.Messages.Single().TextBody);
        var id = await IdOfAsync(RitaEmail);
        var form = await PageAsync(factory.ClientFor(Host), path);
        await InSalonAsync(async services =>
        {
            var users = services.GetRequiredService<IUserService>();
            switch (what)
            {
                case "used":
                    var db = services.GetRequiredService<SalonDbContext>();
                    (await db.Users.SingleAsync(u => u.Id == id)).LastLoginAt = SystemClock.Instance.GetCurrentInstant();
                    await db.SaveChangesAsync();
                    break;
                case "password set by the owner":
                    await users.SetPasswordAsync(id, "Owner-chose-this-9");
                    break;
                default:
                    await users.DeactivateAsync(id);
                    if (what == "off and on again")
                    {
                        await users.ReactivateAsync(id);
                    }

                    break;
            }
        });

        using var visitor = factory.ClientFor(Host);
        (await PageAsync(visitor, path)).ShouldContain(DeadMark);

        // The form opened before the change must not set a password either.
        var fresh = await visitor.GetStringAsync(new Uri("/account/forgot-password", UriKind.Relative));
        using var set = await SetAsync(visitor, form, RitasPassword, IdentityTestClient.AntiForgeryToken(fresh));
        (await set.Content.ReadAsStringAsync()).ShouldContain(DeadMark);
        (await IdentityTestClient.LoginAsync(factory.ClientFor(Host), RitaEmail, RitasPassword)).StatusCode.ShouldBe(HttpStatusCode.OK, "the link set a password it should not");
    }

    [Fact]
    public async Task A_reset_link_used_first_takes_the_invitation_back_too()
    {
        using var owner = await OwnerAsync();
        await AddAsync(owner);
        var invitation = LinkPath(Emails.Messages.Single().TextBody);
        await InSalonAsync(services => services.GetRequiredService<IPasswordResetService>().RequestAsync(RitaEmail));

        using var rita = factory.ClientFor(Host);
        (await PageAsync(rita, invitation)).ShouldContain(FormMark, customMessage: "asking for a reset leaves the invitation alone");
        using var set = await SetAsync(rita, await PageAsync(rita, LinkPath(Emails.Messages[1].TextBody)), RitasPassword);
        set.StatusCode.ShouldBe(HttpStatusCode.Redirect);

        (await PageAsync(rita, invitation)).ShouldContain(DeadMark);
    }

    [Fact]
    public async Task The_link_opens_nothing_on_another_salon_s_address()
    {
        using var owner = await OwnerAsync();
        await AddAsync(owner);

        (await PageAsync(factory.ClientFor($"{_other.Slug}.localhost"), LinkPath(Emails.Messages.Single().TextBody))).ShouldContain(DeadMark);
    }

    [Fact]
    public async Task Only_the_owner_invites_only_their_own_and_only_a_login_never_used()
    {
        var theirs = await factory.CreateUserAsync(_other.Id, "theirs@invite-b.test", Role.Staff);
        using var owner = await OwnerAsync();
        await AddAsync(owner, password: "Front-desk-9");
        var rita = await IdOfAsync(RitaEmail);

        using (var foreign = await PostInviteAsync(owner, theirs.Id))
        {
            foreign.StatusCode.ShouldBe(HttpStatusCode.NotFound, "another salon's login looks like a missing one");
        }

        using (var manager = await factory.SignedInClientAsync(Host, _salon.Id, Role.Manager, "manager@invite-a.test"))
        using (var refused = await PostInviteAsync(manager, rita, "/account/password"))
        {
            refused.Headers.Location.ShouldNotBeNull().OriginalString.ShouldContain("/account/denied");
        }

        (await IdentityTestClient.LoginAsync(factory.ClientFor(Host), RitaEmail, "Front-desk-9")).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await InviteAsync(owner, rita)).ShouldContain("data-testid=\"team-problem\"");
        Emails.Messages.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_email_speaks_the_salon_s_language()
    {
        var polish = await factory.CreateTenantAsync("invite-pl", "pl-PL", "PLN", "Salon Róża");
        var ola = await factory.CreateUserAsync(polish.Id, "ola@invite-pl.test", Role.Staff);
        await using var scope = factory.CreateTenantScope(polish.Id);

        (await scope.ServiceProvider.GetRequiredService<IStaffInvitationService>().SendAsync(ola.Id)).ShouldBe(StaffInvitationOutcome.Sent);

        var email = Emails.Messages.ShouldHaveSingleItem();
        email.Subject.ShouldContain("Salon Róża");
        email.TextBody.ShouldNotBeNull().ShouldContain("zaproszenie", Case.Insensitive);
    }

    private async Task<HttpClient> OwnerAsync()
    {
        var client = factory.ClientFor(Host);
        (await IdentityTestClient.LoginAsync(client, OwnerEmail, IdentityTestClient.Password)).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        return client;
    }

    /// <summary>Adds Rita on the form and returns the team list it leads back to.</summary>
    private static async Task<string> AddAsync(HttpClient owner, string password = "")
    {
        var form = await PageAsync(owner, $"{ListPath}/new");
        using var response = await owner.PostAsync(new Uri($"{ListPath}/new", UriKind.Relative), new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["DisplayName"] = "Rita Reception",
            ["Email"] = RitaEmail,
            ["Role"] = "Receptionist",
            ["Password"] = password,
            ["__RequestVerificationToken"] = IdentityTestClient.AntiForgeryToken(form),
        }));
        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        return await PageAsync(owner, ListPath);
    }

    private static async Task<string> InviteAsync(HttpClient owner, Guid userId)
    {
        using var response = await PostInviteAsync(owner, userId);
        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        response.Headers.Location!.OriginalString.ShouldBe(ListPath);
        return await PageAsync(owner, ListPath);
    }

    private static async Task<HttpResponseMessage> PostInviteAsync(HttpClient client, Guid userId, string tokenPage = $"{ListPath}/new")
        => await client.PostAsync(new Uri($"{ListPath}/{userId}/invite", UriKind.Relative), new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = IdentityTestClient.AntiForgeryToken(await PageAsync(client, tokenPage)),
        }));

    private static Task<HttpResponseMessage> SetAsync(HttpClient client, string form, string password, string? antiForgery = null)
        => client.PostAsync(new Uri("/account/reset-password", UriKind.Relative), new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Token"] = TokenPattern().Match(form).Groups["token"].Value,
            ["Password"] = password,
            ["ConfirmPassword"] = password,
            ["__RequestVerificationToken"] = antiForgery ?? IdentityTestClient.AntiForgeryToken(form),
        }));

    private async Task<Guid> IdOfAsync(string email)
    {
        var id = Guid.Empty;
        await InSalonAsync(async services => id = (await services.GetRequiredService<IUserService>().FindByEmailAsync(email)).ShouldNotBeNull().Id);
        return id;
    }

    private async Task InSalonAsync(Func<IServiceProvider, Task> work)
    {
        await using var scope = factory.CreateTenantScope(_salon.Id);
        await work(scope.ServiceProvider);
    }

    private static async Task<string> PageAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(new Uri(path, UriKind.Relative));
        response.StatusCode.ShouldBe(HttpStatusCode.OK, path);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    private static string LinkPath(string? text)
    {
        var match = LinkPattern().Match(text ?? string.Empty);
        match.Success.ShouldBeTrue("the email holds no link");
        return new Uri(match.Value).PathAndQuery;
    }

    [GeneratedRegex(@"https://[^\s""<]+/account/reset-password\?token=[A-Za-z0-9_-]{43}")]
    private static partial Regex LinkPattern();

    [GeneratedRegex(@"name=""Token""[^>]*value=""(?<token>[^""]*)""|value=""(?<token>[^""]*)""[^>]*name=""Token""")]
    private static partial Regex TokenPattern();
}