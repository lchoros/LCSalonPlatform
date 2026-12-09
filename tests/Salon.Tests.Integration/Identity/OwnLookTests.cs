using System.Net;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Salon.Core.Identity;
using Salon.Core.Staff;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Services.Identity;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Identity;

/// <summary>
/// Each signed-in person picks light or dark for their own back office (ADR 0128): on <c>/admin/look</c>, reached from
/// the side menu. The choice is kept on their login, so it comes back on the next request and on another device after
/// signing in, and it changes nothing for anybody else. The server writes it on <c>&lt;html data-theme&gt;</c> of the
/// back office only: the salon's public pages stay light for everybody. Light is the default and its markup is exactly
/// what it was before the choice existed.
/// </summary>
[Collection(SharedDatabase.Name)]
public partial class OwnLookTests(SalonWebApplicationFactory factory) : IAsyncLifetime
{
    private const string Path = "/admin/look";
    private const string HostA = "studio-20.localhost";
    private const string HostB = "salon-pl.localhost";
    private const string LightHtml = "<html lang=\"en-GB\" class=\"h-full bg-stone-50\" data-accent=\"purple\">";
    private const string DarkHtml = "<html lang=\"en-GB\" class=\"h-full bg-stone-50\" data-accent=\"purple\" data-theme=\"dark\">";

    private Tenant _studio = null!;
    private Tenant _polish = null!;

    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        _studio = await factory.CreateTenantAsync("studio-20", name: "Studio 20");
        _polish = await factory.CreateTenantAsync("salon-pl", "pl-PL", "PLN", "Salon PL");
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Light_is_the_default_and_its_markup_is_unchanged()
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);

        var dashboard = await GetOkAsync(owner, "/admin");
        dashboard.ShouldContain(LightHtml);
        dashboard.ShouldNotContain("data-theme");
        // The way in: the side menu, which is the phone's Menu drawer too.
        dashboard.ShouldContain("href=\"/admin/look\" data-testid=\"nav-look\"");

        var page = await GetOkAsync(owner, Path);
        page.ShouldContain("data-testid=\"own-look-form\"");
        Choices(page).ShouldBe(["light", "dark", "device"]);
        Chosen(page).ShouldBe("light");
        page.ShouldContain("href=\"/account/password\" data-testid=\"own-look-password\"");
        page.ShouldNotContain("data-theme");
        (await LookOfAsync(_studio.Id, "owner@" + HostA)).ShouldBe(Look.Light);
    }

    [Fact]
    public async Task A_choice_is_saved_confirmed_and_comes_back_on_the_next_request_and_after_signing_in_again()
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);

        var response = await PostAsync(owner, "dark");

        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        response.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe(Path);
        var after = await GetOkAsync(owner, Path);
        after.ShouldContain(DarkHtml);
        after.ShouldContain("Saved. Your back office is dark.");
        Chosen(after).ShouldBe("dark");
        (await GetOkAsync(owner, "/admin/appointments")).ShouldContain(DarkHtml);
        (await LookOfAsync(_studio.Id, "owner@" + HostA)).ShouldBe(Look.Dark);

        // Another device: a fresh sign-in finds it, because it lives on the login and not in a cookie.
        using (var elsewhere = factory.ClientFor(HostA))
        {
            (await IdentityTestClient.LoginAsync(elsewhere, "owner@" + HostA, IdentityTestClient.Password)).StatusCode.ShouldBe(HttpStatusCode.Redirect);
            (await GetOkAsync(elsewhere, "/admin")).ShouldContain(DarkHtml);
        }

        // Same as this device is written for the stylesheet to decide; light again is the markup of before.
        (await PostAsync(owner, "device")).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        var device = await GetOkAsync(owner, Path);
        device.ShouldContain("data-accent=\"purple\" data-theme=\"device\">");
        device.ShouldContain("Saved. Your back office follows this device.");

        (await PostAsync(owner, "light")).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        var light = await GetOkAsync(owner, Path);
        light.ShouldContain(LightHtml);
        light.ShouldNotContain("data-theme");
        light.ShouldContain("Saved. Your back office is light.");
    }

    [Fact]
    public async Task Choosing_signs_nobody_out_and_reaches_a_session_that_was_already_open()
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        using var otherDevice = factory.ClientFor(HostA);
        (await IdentityTestClient.LoginAsync(otherDevice, "owner@" + HostA, IdentityTestClient.Password)).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await GetOkAsync(otherDevice, "/admin")).ShouldContain(LightHtml);
        var stampBefore = await StampOfAsync(_studio.Id, "owner@" + HostA);

        (await PostAsync(owner, "dark")).StatusCode.ShouldBe(HttpStatusCode.Redirect);

        (await StampOfAsync(_studio.Id, "owner@" + HostA)).ShouldBe(stampBefore, "a look is not a security change");
        // The device that signed in before the change is still signed in, and wears the new look on its next request:
        // the choice is read from the login each time, not carried in its cookie.
        (await GetOkAsync(otherDevice, "/admin")).ShouldContain(DarkHtml);
    }

    [Fact]
    public async Task One_persons_choice_does_not_change_anybody_elses_in_the_same_salon()
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        using var rita = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Receptionist);

        (await PostAsync(owner, "dark")).StatusCode.ShouldBe(HttpStatusCode.Redirect);

        (await GetOkAsync(owner, "/admin")).ShouldContain(DarkHtml);
        var hers = await GetOkAsync(rita, "/admin");
        hers.ShouldContain(LightHtml);
        hers.ShouldNotContain("data-theme");
        Chosen(await GetOkAsync(rita, Path)).ShouldBe("light");
    }

    [Theory]
    [InlineData(Role.Owner)]
    [InlineData(Role.Manager)]
    [InlineData(Role.Receptionist)]
    [InlineData(Role.Staff)]
    public async Task Every_role_sets_its_own(Role role)
    {
        using var client = await factory.SignedInClientAsync(HostA, _studio.Id, role);

        (await PostAsync(client, "dark")).StatusCode.ShouldBe(HttpStatusCode.Redirect);

        (await GetOkAsync(client, Path)).ShouldContain(DarkHtml);
        (await GetOkAsync(client, "/admin")).ShouldContain(DarkHtml);
        (await LookOfAsync(_studio.Id, $"{role.ToString().ToLowerInvariant()}@{HostA}")).ShouldBe(Look.Dark);
    }

    [Fact]
    public async Task A_post_without_the_anti_forgery_token_is_refused()
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);

        var response = await owner.PostAsync(new Uri(Path, UriKind.Relative), Form("dark", token: null));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await LookOfAsync(_studio.Id, "owner@" + HostA)).ShouldBe(Look.Light);
    }

    [Theory]
    [InlineData("neon")]
    [InlineData("Dark")]
    [InlineData("1")]
    [InlineData("")]
    public async Task A_look_the_page_does_not_offer_is_refused_and_nothing_is_saved(string value)
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);

        var response = await PostAsync(owner, value);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
        html.ShouldContain("Choose light, dark or the same as this device.");
        html.ShouldNotContain("data-theme");
        (await LookOfAsync(_studio.Id, "owner@" + HostA)).ShouldBe(Look.Light);
    }

    [Fact]
    public async Task Nobody_signed_out_gets_the_page_and_the_platform_domain_has_none()
    {
        using var anonymous = factory.ClientFor(HostA);
        (await anonymous.GetAsync(new Uri(Path, UriKind.Relative))).Headers.Location.ShouldNotBeNull().AbsolutePath.ShouldBe("/account/login");

        using var platform = factory.ClientFor("localhost");
        (await platform.GetAsync(new Uri(Path, UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task The_public_pages_stay_light_for_a_signed_in_person_who_chose_dark()
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        (await PostAsync(owner, "dark")).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await GetOkAsync(owner, "/admin")).ShouldContain(DarkHtml);

        // The client's pages and the person's own sign-in pages wear the public look, with the way back to the admin.
        foreach (var path in new[] { "/book", "/about", "/team", "/privacy", "/account/password" })
        {
            var html = await GetOkAsync(owner, path);
            html.ShouldContain(LightHtml, customMessage: path);
            html.ShouldNotContain("data-theme", customMessage: path);
        }

        // "Not allowed" answers 403 with a page of its own, in the public look.
        using (var denied = await owner.GetAsync(new Uri("/account/denied", UriKind.Relative)))
        {
            var html = await denied.Content.ReadAsStringAsync();
            html.ShouldContain(LightHtml);
            html.ShouldNotContain("data-theme");
        }

        // Pages that are switched off or missing answer with the public look too.
        foreach (var path in new[] { "/my-bookings", "/account/signup", "/no-such-page" })
        {
            using var response = await owner.GetAsync(new Uri(path, UriKind.Relative));
            (await response.Content.ReadAsStringAsync()).ShouldNotContain("data-theme", customMessage: path);
        }

        // Signed out: the sign-in page is light and nothing of the choice is left in the browser.
        var token = IdentityTestClient.AntiForgeryToken(await GetOkAsync(owner, "/admin"));
        using var logout = await owner.PostAsync(
            new Uri("/account/logout", UriKind.Relative),
            new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = token }));
        logout.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        var login = await GetOkAsync(owner, IdentityTestClient.LoginPath);
        login.ShouldContain(LightHtml);
        login.ShouldNotContain("data-theme");
    }

    [Fact]
    public async Task The_dashboard_and_my_day_wear_the_dark_look_when_chosen()
    {
        const string email = "anna@studio-20.test";
        var anna = await PersonAsync(_studio.Id, "Anna Stylist");
        await factory.CreateUserAsync(_studio.Id, email, Role.Staff);
        await LinkAsync(_studio.Id, anna, email);
        using var client = factory.ClientFor(HostA);
        (await IdentityTestClient.LoginAsync(client, email, IdentityTestClient.Password)).StatusCode.ShouldBe(HttpStatusCode.Redirect);

        (await PostAsync(client, "dark")).StatusCode.ShouldBe(HttpStatusCode.Redirect);

        var dashboard = await GetOkAsync(client, "/admin");
        dashboard.ShouldContain(DarkHtml);
        dashboard.ShouldContain("data-testid=\"dashboard\"");
        var myDay = await GetOkAsync(client, "/admin/my-day");
        myDay.ShouldContain(DarkHtml);
        myDay.ShouldContain("data-testid=\"my-day-person\">Anna Stylist<");
    }

    [Fact]
    public async Task Another_salons_login_can_neither_read_nor_set_a_look_here()
    {
        using var polishOwner = await factory.SignedInClientAsync(HostB, _polish.Id, Role.Owner);
        (await PostAsync(polishOwner, "dark")).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        var polishUser = await UserIdAsync(_polish.Id, "owner@" + HostB);
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        var studioUser = await UserIdAsync(_studio.Id, "owner@" + HostA);

        // In Studio 20's scope the Polish login does not exist: no look to read, none to set.
        await using (var scope = factory.CreateTenantScope(_studio.Id))
        {
            var looks = scope.ServiceProvider.GetRequiredService<IOwnLookService>();
            (await looks.GetAsync(polishUser)).ShouldBe(Look.Light);
            (await looks.SetAsync(polishUser, Look.SameAsDevice)).ShouldBeFalse();
        }

        await using (var scope = factory.CreateTenantScope(_polish.Id))
        {
            var looks = scope.ServiceProvider.GetRequiredService<IOwnLookService>();
            (await looks.GetAsync(polishUser)).ShouldBe(Look.Dark, "the Polish owner's own choice is untouched");
            (await looks.SetAsync(studioUser, Look.Dark)).ShouldBeFalse();
        }

        (await LookOfAsync(_studio.Id, "owner@" + HostA)).ShouldBe(Look.Light);

        // The Polish sign-in cookie carried to Studio 20's address is nobody there: no page, no dark look.
        var cookie = await AuthCookieAsync(HostB, "owner@" + HostB);
        using var carried = factory.ClientFor(HostA, handleCookies: false);
        carried.DefaultRequestHeaders.Add("Cookie", cookie);
        using var page = await carried.GetAsync(new Uri(Path, UriKind.Relative));
        page.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        page.Headers.Location.ShouldNotBeNull().AbsolutePath.ShouldBe("/account/login");
        using var admin = await carried.GetAsync(new Uri("/admin", UriKind.Relative));
        (await admin.Content.ReadAsStringAsync()).ShouldNotContain("data-theme");
    }

    [Fact]
    public async Task A_login_turned_off_has_no_look_to_read_or_set()
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        using var rita = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Receptionist);
        (await PostAsync(rita, "dark")).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        var ritaId = await UserIdAsync(_studio.Id, "receptionist@" + HostA);

        await using (var scope = factory.CreateTenantScope(_studio.Id))
        {
            await scope.ServiceProvider.GetRequiredService<IUserService>().DeactivateAsync(ritaId);
            var looks = scope.ServiceProvider.GetRequiredService<IOwnLookService>();
            (await looks.GetAsync(ritaId)).ShouldBe(Look.Light);
            (await looks.SetAsync(ritaId, Look.Light)).ShouldBeFalse();
        }

        // Her session ends as it always did; the sign-in page she meets is light.
        using var next = await rita.GetAsync(new Uri("/admin", UriKind.Relative));
        next.Headers.Location.ShouldNotBeNull().AbsolutePath.ShouldBe("/account/login");
        (await GetOkAsync(rita, IdentityTestClient.LoginPath)).ShouldNotContain("data-theme");
    }

    [Fact]
    public async Task The_page_speaks_the_salon_language()
    {
        using var owner = await factory.SignedInClientAsync(HostB, _polish.Id, Role.Owner);

        var html = await GetOkAsync(owner, Path);

        html.ShouldContain("Jasny czy ciemny");
        html.ShouldContain("Tak jak to urządzenie");
        (await PostAsync(owner, "dark")).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await GetOkAsync(owner, Path)).ShouldContain("Zapisano. Twój panel jest ciemny.");
    }

    private static async Task<string> GetOkAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(new Uri(path, UriKind.Relative));
        response.StatusCode.ShouldBe(HttpStatusCode.OK, path);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string look)
    {
        var token = IdentityTestClient.AntiForgeryToken(await GetOkAsync(client, Path));
        return await client.PostAsync(new Uri(Path, UriKind.Relative), Form(look, token));
    }

    private static FormUrlEncodedContent Form(string look, string? token)
    {
        var fields = new Dictionary<string, string> { ["Look"] = look };
        if (token is not null)
        {
            fields["__RequestVerificationToken"] = token;
        }

        return new FormUrlEncodedContent(fields);
    }

    private async Task<string> AuthCookieAsync(string host, string email)
    {
        using var client = factory.ClientFor(host, handleCookies: false);
        var form = await client.GetAsync(new Uri(IdentityTestClient.LoginPath, UriKind.Relative));
        var antiForgeryCookie = form.Headers.GetValues("Set-Cookie").Select(v => v.Split(';')[0]).First(v => v.StartsWith(".AspNetCore.Antiforgery", StringComparison.Ordinal));
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(IdentityTestClient.LoginPath, UriKind.Relative))
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["Email"] = email,
                ["Password"] = IdentityTestClient.Password,
                ["__RequestVerificationToken"] = IdentityTestClient.AntiForgeryToken(await form.Content.ReadAsStringAsync()),
            }),
        };
        request.Headers.Add("Cookie", antiForgeryCookie);
        using var response = await client.SendAsync(request);
        return IdentityTestClient.AuthCookie(response).ShouldNotBeNull("the sign-in did not issue a cookie");
    }

    private async Task<Look> LookOfAsync(Guid tenantId, string email)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
        return await db.Users.Where(u => u.Email == email).Select(u => u.Look).SingleAsync();
    }

    private async Task<string> StampOfAsync(Guid tenantId, string email)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
        return await db.Users.Where(u => u.Email == email).Select(u => u.SecurityStamp).SingleAsync();
    }

    private async Task<Guid> UserIdAsync(Guid tenantId, string email)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
        return await db.Users.Where(u => u.Email == email).Select(u => u.Id).SingleAsync();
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

    /// <summary>Straight to the column, as the owner's form would leave it (ADR 0125).</summary>
    private async Task LinkAsync(Guid tenantId, Guid staffMemberId, string email)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
        var userId = await db.Users.Where(u => u.Email == email).Select(u => u.Id).SingleAsync();
        await db.StaffMembers.Where(s => s.Id == staffMemberId).ExecuteUpdateAsync(s => s.SetProperty(m => m.UserId, userId));
    }

    private static List<string> Choices(string html) => [.. ChoicePattern().Matches(html).Select(m => m.Groups[1].Value)];

    private static string Chosen(string html) => ChosenPattern().Match(html).Groups[1].Value;

    [GeneratedRegex("name=\"Look\" type=\"radio\" value=\"([a-z]+)\"")]
    private static partial Regex ChoicePattern();

    [GeneratedRegex("name=\"Look\" type=\"radio\" value=\"([a-z]+)\" checked=\"checked\"")]
    private static partial Regex ChosenPattern();
}