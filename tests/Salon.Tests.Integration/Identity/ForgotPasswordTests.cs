using System.Net;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Salon.Core.Identity;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Identity;

/// <summary>
/// "Forgot password?" (ADR 0145): a link by email to the salon's own address, alive for an hour and good for one new
/// password. The page never says whether a login exists; opening the link uses nothing; setting the password ends a
/// lockout and every other session.
/// </summary>
[Collection(SharedDatabase.Name)]
public partial class ForgotPasswordTests(SalonWebApplicationFactory factory) : IAsyncLifetime
{
    private const string ForgotPath = "/account/forgot-password";
    private const string NewPassword = "New-password-9";

    private Tenant _salon = null!;
    private Tenant _other = null!;
    private User _owner = null!;

    private string Host => $"{_salon.Slug}.localhost";

    private RecordingEmailSender Emails => factory.Services.GetRequiredService<RecordingEmailSender>();

    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        _salon = await factory.CreateTenantAsync("reset-a");
        _other = await factory.CreateTenantAsync("reset-b");
        _owner = await factory.CreateUserAsync(_salon.Id, "owner@reset-a.test", Role.Owner);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task A_person_who_forgot_their_password_gets_a_link_sets_a_new_one_and_signs_in_with_it()
    {
        using var client = factory.ClientFor(Host);
        var login = await client.GetStringAsync(new Uri(IdentityTestClient.LoginPath, UriKind.Relative));
        login.ShouldContain($"href=\"{ForgotPath}\"");

        await AskAsync(client, "Owner@Reset-A.test ");

        var email = Emails.Messages.ShouldHaveSingleItem();
        email.To.ShouldBe("owner@reset-a.test");
        var link = LinkIn(email.TextBody);
        link.ShouldStartWith($"https://{Host}/account/reset-password?token=");

        // Opening the link (a mail scanner does too) uses nothing: the second look still offers the form.
        var resetPath = new Uri(link).PathAndQuery;
        using (var first = await client.GetAsync(new Uri(resetPath, UriKind.Relative)))
        {
            first.StatusCode.ShouldBe(HttpStatusCode.OK);
            first.Headers.CacheControl?.NoStore.ShouldBe(true);
            first.Headers.GetValues("Referrer-Policy").ShouldBe(["no-referrer"]);
        }

        var form = await client.GetStringAsync(new Uri(resetPath, UriKind.Relative));
        form.ShouldContain("data-testid=\"reset-form\"");

        using var set = await SetAsync(client, form, NewPassword, NewPassword);
        set.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        set.Headers.Location!.OriginalString.ShouldBe(IdentityTestClient.LoginPath + "?reset=done");
        (await client.GetStringAsync(set.Headers.Location)).ShouldContain("data-testid=\"password-changed\"");

        using (var old = await IdentityTestClient.LoginAsync(factory.ClientFor(Host), "owner@reset-a.test", IdentityTestClient.Password))
        {
            old.StatusCode.ShouldBe(HttpStatusCode.OK, "the old password still signed in");
        }

        using (var fresh = await IdentityTestClient.LoginAsync(factory.ClientFor(Host), "owner@reset-a.test", NewPassword))
        {
            fresh.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        }

        // Used once, the link opens nothing more.
        (await client.GetStringAsync(new Uri(resetPath, UriKind.Relative))).ShouldContain("data-testid=\"reset-link-dead\"");
    }

    [Fact]
    public async Task An_email_with_no_login_here_gets_the_same_answer_and_no_message()
    {
        using var client = factory.ClientFor(Host);

        var known = await AskAsync(client, "owner@reset-a.test");
        var unknown = await AskAsync(client, "nobody@reset-a.test");

        unknown.ShouldBe(known);
        Emails.Messages.Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_login_that_was_turned_off_gets_no_message()
    {
        await using (var scope = factory.CreateTenantScope(_salon.Id))
        {
            await scope.ServiceProvider.GetRequiredService<Salon.Services.Identity.IUserService>().DeactivateAsync(_owner.Id);
        }

        await AskAsync(factory.ClientFor(Host), "owner@reset-a.test");

        Emails.Messages.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_link_opens_nothing_on_another_salon_s_address()
    {
        await AskAsync(factory.ClientFor(Host), "owner@reset-a.test");
        var resetPath = new Uri(LinkIn(Emails.Messages.Single().TextBody)).PathAndQuery;

        using var elsewhere = factory.ClientFor($"{_other.Slug}.localhost");

        (await elsewhere.GetStringAsync(new Uri(resetPath, UriKind.Relative))).ShouldContain("data-testid=\"reset-link-dead\"");
    }

    [Fact]
    public async Task A_link_an_hour_old_opens_nothing_and_cannot_set_a_password()
    {
        using var client = factory.ClientFor(Host);
        await AskAsync(client, "owner@reset-a.test");
        var resetPath = new Uri(LinkIn(Emails.Messages.Single().TextBody)).PathAndQuery;
        var form = await client.GetStringAsync(new Uri(resetPath, UriKind.Relative));

        await using (var scope = factory.CreateTenantScope(_salon.Id))
        {
            var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
            var link = await db.StaffLoginLinks.SingleAsync();
            link.ExpiresAt = SystemClock.Instance.GetCurrentInstant() - Duration.FromSeconds(1);
            await db.SaveChangesAsync();
        }

        (await client.GetStringAsync(new Uri(resetPath, UriKind.Relative))).ShouldContain("data-testid=\"reset-link-dead\"");
        using var set = await SetAsync(client, form, NewPassword, NewPassword);
        (await set.Content.ReadAsStringAsync()).ShouldContain("data-testid=\"reset-link-dead\"");
        (await IdentityTestClient.LoginAsync(factory.ClientFor(Host), "owner@reset-a.test", IdentityTestClient.Password)).StatusCode.ShouldBe(HttpStatusCode.Redirect);
    }

    [Fact]
    public async Task Asking_again_takes_back_the_earlier_link()
    {
        using var client = factory.ClientFor(Host);
        await AskAsync(client, "owner@reset-a.test");
        await AskAsync(client, "owner@reset-a.test");

        var first = new Uri(LinkIn(Emails.Messages[0].TextBody)).PathAndQuery;
        var second = new Uri(LinkIn(Emails.Messages[1].TextBody)).PathAndQuery;

        (await client.GetStringAsync(new Uri(first, UriKind.Relative))).ShouldContain("data-testid=\"reset-link-dead\"");
        (await client.GetStringAsync(new Uri(second, UriKind.Relative))).ShouldContain("data-testid=\"reset-form\"");
    }

    [Fact]
    public async Task Three_links_an_hour_and_then_the_same_answer_with_nothing_sent()
    {
        using var client = factory.ClientFor(Host);

        var answers = new List<string>();
        for (var i = 0; i < 4; i++)
        {
            answers.Add(await AskAsync(client, "owner@reset-a.test"));
        }

        answers.Distinct().ShouldHaveSingleItem();
        Emails.Messages.Count.ShouldBe(3);
    }

    [Fact]
    public async Task A_short_or_mistyped_password_is_refused_and_the_link_still_works()
    {
        using var client = factory.ClientFor(Host);
        await AskAsync(client, "owner@reset-a.test");
        var resetPath = new Uri(LinkIn(Emails.Messages.Single().TextBody)).PathAndQuery;
        var form = await client.GetStringAsync(new Uri(resetPath, UriKind.Relative));

        using (var tooShort = await SetAsync(client, form, "short", "short"))
        {
            tooShort.StatusCode.ShouldBe(HttpStatusCode.OK);
            (await tooShort.Content.ReadAsStringAsync()).ShouldContain("data-testid=\"reset-form\"");
        }

        // Eight spaces are long enough for the page but no password at all: refused, and the link is not spent on it.
        using (var blank = await SetAsync(client, form, "        ", "        "))
        {
            blank.StatusCode.ShouldBe(HttpStatusCode.OK);
            (await blank.Content.ReadAsStringAsync()).ShouldContain("data-testid=\"reset-form\"");
        }

        using (var mistyped = await SetAsync(client, form, NewPassword, NewPassword + "x"))
        {
            mistyped.StatusCode.ShouldBe(HttpStatusCode.OK);
            (await mistyped.Content.ReadAsStringAsync()).ShouldContain("data-testid=\"reset-form\"");
        }

        using var right = await SetAsync(client, form, NewPassword, NewPassword);
        right.StatusCode.ShouldBe(HttpStatusCode.Redirect);
    }

    [Fact]
    public async Task A_new_password_ends_a_lockout_and_signs_out_every_other_session()
    {
        using var desk = factory.ClientFor(Host);
        (await IdentityTestClient.LoginAsync(desk, "owner@reset-a.test", IdentityTestClient.Password)).StatusCode.ShouldBe(HttpStatusCode.Redirect);

        await using (var scope = factory.CreateTenantScope(_salon.Id))
        {
            var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
            var user = await db.Users.SingleAsync(u => u.Id == _owner.Id);
            user.FailedLoginCount = 5;
            user.LockedOutUntil = SystemClock.Instance.GetCurrentInstant() + Duration.FromMinutes(15);
            await db.SaveChangesAsync();
        }

        using var phone = factory.ClientFor(Host);
        await AskAsync(phone, "owner@reset-a.test");
        var form = await phone.GetStringAsync(new Uri(new Uri(LinkIn(Emails.Messages.Single().TextBody)).PathAndQuery, UriKind.Relative));
        (await SetAsync(phone, form, NewPassword, NewPassword)).StatusCode.ShouldBe(HttpStatusCode.Redirect);

        (await IdentityTestClient.LoginAsync(factory.ClientFor(Host), "owner@reset-a.test", NewPassword)).StatusCode.ShouldBe(HttpStatusCode.Redirect, "the lockout outlived the new password");
        using var stale = await desk.GetAsync(new Uri("/admin", UriKind.Relative));
        stale.StatusCode.ShouldBe(HttpStatusCode.Redirect, "the session from before the new password still opens the back office");
        stale.Headers.Location!.AbsolutePath.ShouldBe(IdentityTestClient.LoginPath);
    }

    [Fact]
    public async Task When_the_mail_server_is_down_the_page_gives_the_same_answer()
    {
        using var client = factory.ClientFor(Host);
        var known = await AskAsync(client, "nobody@reset-a.test");

        Emails.Fail = true;
        var failed = await AskAsync(client, "owner@reset-a.test");

        failed.ShouldBe(known);
    }

    /// <summary>Asks for a link and returns the page the answer leads to, after the redirect.</summary>
    private static async Task<string> AskAsync(HttpClient client, string email)
    {
        var page = await client.GetStringAsync(new Uri(ForgotPath, UriKind.Relative));
        using var response = await client.PostAsync(new Uri(ForgotPath, UriKind.Relative), new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Email"] = email,
            ["__RequestVerificationToken"] = IdentityTestClient.AntiForgeryToken(page),
        }));
        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        var answer = await client.GetStringAsync(response.Headers.Location);
        answer.ShouldContain("data-testid=\"reset-sent\"");
        return response.Headers.Location!.OriginalString + "\n" + AntiForgeryPattern().Replace(answer, string.Empty);
    }

    private static Task<HttpResponseMessage> SetAsync(HttpClient client, string form, string password, string confirm)
        => client.PostAsync(new Uri("/account/reset-password", UriKind.Relative), new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Token"] = TokenPattern().Match(form).Groups["token"].Value,
            ["Password"] = password,
            ["ConfirmPassword"] = confirm,
            ["__RequestVerificationToken"] = IdentityTestClient.AntiForgeryToken(form),
        }));

    private static string LinkIn(string? text)
    {
        var match = LinkPattern().Match(text ?? string.Empty);
        match.Success.ShouldBeTrue("the email holds no reset link");
        return match.Value;
    }

    [GeneratedRegex(@"https://[^\s""<]+/account/reset-password\?token=[A-Za-z0-9_-]{43}")]
    private static partial Regex LinkPattern();

    [GeneratedRegex(@"name=""Token""[^>]*value=""(?<token>[^""]*)""|value=""(?<token>[^""]*)""[^>]*name=""Token""")]
    private static partial Regex TokenPattern();

    [GeneratedRegex(@"<input[^>]*__RequestVerificationToken[^>]*>")]
    private static partial Regex AntiForgeryPattern();
}