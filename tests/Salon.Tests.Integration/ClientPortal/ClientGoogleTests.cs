using System.Collections.Concurrent;
using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using NodaTime;
using Salon.Core.Clients;
using Salon.Core.Messaging;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Services.Clients;
using Salon.Tests.Integration.Infrastructure;
using Salon.Web.Framework.ClientPortal;

namespace Salon.Tests.Integration.ClientPortal;

/// <summary>
/// "Continue with Google" for a salon's clients (ADR 0163), with a pretend Google. The address Google answers for opens
/// the card that holds it, as an emailed code would; everything about whose card it is stays as ADR 0159 says. Only the
/// browser that began a trip can end it, at the salon where it began.
/// </summary>
[Collection(SharedDatabase.Name)]
public partial class ClientGoogleTests(SalonWebApplicationFactory factory) : IAsyncLifetime
{
    private const string HostA = "studio-20.localhost";
    private const string HostB = "warsaw.localhost";
    private const string Platform = "app.localhost";
    private const string SignInPath = "/my-bookings/password";
    private const string AccountPath = "/my-bookings/account";
    private const string FinishPath = "/my-bookings/account/password";
    private const string StartPath = "/my-bookings/google";
    private const string DonePath = "/my-bookings/google/done";
    private const string CallbackPath = "/signin/google";
    private const string VisitsPath = "/my-bookings";
    private const string ClientCookie = "salon.client";
    private const string Olivia = "olivia@gmail.com";
    private const string OliviaPhone = "+447700900111";

    private readonly PretendGoogle _google = new();
    private readonly ConcurrentQueue<string> _log = new();
    private Tenant _studio = null!;
    private Tenant _warsaw = null!;
    private WebApplicationFactory<Program> _host = null!;

    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        _studio = await factory.CreateTenantAsync("studio-20", name: "Studio 20");
        _warsaw = await factory.CreateTenantAsync("warsaw", name: "Warsaw");
        _host = HostWith([]);
    }

    public async Task DisposeAsync() => await _host.DisposeAsync();

    [Theory]
    [InlineData("Features:ClientGoogle", "false")]
    [InlineData("Features:ClientPasswords", "false")]
    [InlineData("Features:ClientPortal", "false")]
    [InlineData("Features:TextCodes", "true")]
    [InlineData("Google:ClientId", "")]
    [InlineData("Google:ClientSecret", "")]
    public async Task Without_the_flag_or_the_keys_there_is_no_button_and_no_page(string setting, string value)
    {
        await using var host = HostWith(new() { [setting] = value });
        using var browser = Browser(host);

        (await browser.PostAsync(new Uri(StartPath, UriKind.Relative), new FormUrlEncodedContent([]))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await browser.GetAsync(new Uri(DonePath, UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        using var platform = Browser(host, Platform);
        (await platform.GetAsync(new Uri(CallbackPath, UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        var page = await browser.GetAsync(new Uri(SignInPath, UriKind.Relative));
        (await page.Content.ReadAsStringAsync()).ShouldNotContain("continue-google");
    }

    [Fact]
    public async Task The_privacy_notice_names_google_only_while_the_button_is_there()
    {
        const string said = "Google gives us your name and email address.";
        using var browser = Browser();
        (await GetAsync(browser, "/privacy")).ShouldContain(said);

        await using var without = HostWith(new() { ["Features:ClientGoogle"] = "false" });
        using var other = Browser(without);
        (await GetAsync(other, "/privacy")).ShouldNotContain("Google");
    }

    [Fact]
    public async Task The_button_is_on_sign_in_and_create_account_and_not_where_a_password_was_forgotten()
    {
        using var browser = Browser();

        foreach (var path in new[] { SignInPath, AccountPath })
        {
            var page = await GetAsync(browser, path);
            page.ShouldContain("Continue with Google", Case.Sensitive, path);
            page.ShouldContain($"formaction=\"{StartPath}\"", Case.Sensitive, path);
        }

        (await GetAsync(browser, "/my-bookings/forgot-password")).ShouldNotContain("Continue with Google");
        using var polish = Browser(hostName: "gdansk.localhost");
        await factory.CreateTenantAsync("gdansk", "pl-PL", "PLN", "Gdańsk");
        polish.DefaultRequestHeaders.AcceptLanguage.ParseAdd("pl-PL");
        (await GetAsync(polish, SignInPath)).ShouldContain("Kontynuuj z Google");
    }

    [Fact]
    public async Task A_known_client_is_signed_in_without_a_code_a_password_or_a_question()
    {
        await CardAsync("Olivia", OliviaPhone, Olivia);
        _google.Account = new GoogleAccount(Olivia, true, "Liv", "Smith");
        using var browser = Browser();

        var done = await TripAsync(browser, stay: true);

        done.Headers.Location!.OriginalString.ShouldBe(VisitsPath);
        Cookies(done, ClientCookie).ShouldAllBe(c => c.Contains("expires=", StringComparison.OrdinalIgnoreCase), "the tick on the sign-in page counts here too");
        Cookies(done, ClientCookie).Count.ShouldBe(2);
        (await GetAsync(browser, VisitsPath)).ShouldContain("data-testid=\"portal-sign-out\"");
        var card = (await CardsAsync()).ShouldHaveSingleItem();
        (card.FirstName, card.LastName).ShouldBe(("Olivia", "Brown"), "the salon's name for the client stays");
        (await ReadAsync(db => db.ClientLogins.CountAsync())).ShouldBe(0, "no password is needed");
        (await ReadAsync(db => db.PhoneVerifications.CountAsync())).ShouldBe(0);
        Emails().ShouldBeEmpty();
        Sms().ShouldBeEmpty();
        done.Headers.CacheControl!.NoStore.ShouldBeTrue();
        done.Headers.GetValues("Referrer-Policy").ShouldBe(["no-referrer"]);

        using var shared = Browser();
        Cookies(await TripAsync(shared), ClientCookie).ShouldAllBe(c => !c.Contains("expires=", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Signing_in_with_google_leaves_other_devices_and_the_password_alone()
    {
        var cardId = await CardAsync("Olivia", OliviaPhone, Olivia);
        await ReadAsync(async db =>
        {
            db.ClientLogins.Add(new ClientLogin { ClientId = cardId, PasswordHash = "kept" });
            return await db.SaveChangesAsync();
        });
        _google.Account = new GoogleAccount(Olivia, true);
        using var phone = Browser();
        await TripAsync(phone);
        using var tablet = Browser();

        await TripAsync(tablet);

        (await phone.GetAsync(new Uri(VisitsPath, UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ReadAsync(db => db.ClientLogins.AsNoTracking().SingleAsync())).PasswordHash.ShouldBe("kept");
    }

    [Fact]
    public async Task Somebody_new_checks_the_name_adds_a_mobile_and_is_in_without_a_password()
    {
        _google.Account = new GoogleAccount(Olivia, true, "Olivia", "Brown");
        using var browser = Browser();

        var done = await TripAsync(browser);

        done.Headers.Location!.OriginalString.ShouldBe(FinishPath);
        Cookies(done, ClientCookie).ShouldBeEmpty();
        (await CardsAsync()).ShouldBeEmpty("a card is made when the form is sent");
        var form = await GetAsync(browser, FinishPath);
        form.ShouldContain("name=\"FirstName\" value=\"Olivia\"");
        form.ShouldContain("name=\"LastName\" value=\"Brown\"");
        form.ShouldNotContain("name=\"Password\"");
        form.ShouldNotContain("Choose your password");

        var empty = await PostAsync(browser, FinishPath, form, new() { ["FirstName"] = "Olivia", ["LastName"] = "Brown" });
        WebUtility.HtmlDecode(await empty.Content.ReadAsStringAsync()).ShouldContain("Enter your mobile number.");

        var saved = await PostAsync(browser, FinishPath, form, NewClient());

        saved.Headers.Location!.OriginalString.ShouldBe(VisitsPath);
        (await GetAsync(browser, VisitsPath)).ShouldContain("data-testid=\"portal-sign-out\"");
        var card = (await CardsAsync()).ShouldHaveSingleItem();
        (card.FirstName, card.LastName, card.Phone, card.PhoneUnproven, card.Email).ShouldBe(("Olivia", "Brown", OliviaPhone, true, Olivia));
        (await ReadAsync(db => db.ClientLogins.CountAsync())).ShouldBe(0);
        Emails().ShouldBeEmpty();
        Sms().ShouldBeEmpty();
        (await browser.GetAsync(new Uri(FinishPath, UriKind.Relative))).Headers.Location!.OriginalString.ShouldBe(AccountPath, "the proof is spent");

        using var later = Browser();
        (await TripAsync(later)).Headers.Location!.OriginalString.ShouldBe(VisitsPath, "nothing is asked twice");
    }

    [Fact]
    public async Task A_card_without_a_mobile_is_asked_only_for_that_and_other_devices_stay_in()
    {
        var cardId = await CardAsync("Olivia", null, Olivia);
        _google.Account = new GoogleAccount(Olivia, true, "Liv", "Smith");
        using var browser = Browser();
        (await TripAsync(browser)).Headers.Location!.OriginalString.ShouldBe(FinishPath);

        var form = await GetAsync(browser, FinishPath);
        form.ShouldContain("This is the account of Olivia Brown.");
        form.ShouldNotContain("name=\"FirstName\"");
        (await PostAsync(browser, FinishPath, form, new() { ["Phone"] = "07700 900111" })).Headers.Location!.OriginalString.ShouldBe(VisitsPath);

        var card = (await CardsAsync()).ShouldHaveSingleItem();
        (card.Id, card.FirstName, card.Phone).ShouldBe((cardId, "Olivia", OliviaPhone));
        card.SessionsValidFrom.ShouldBeNull("nobody is signed out");
    }

    [Fact]
    public async Task A_mobile_on_another_card_is_proven_by_text_first()
    {
        var known = await CardAsync("Olivia", OliviaPhone, null);
        _google.Account = new GoogleAccount(Olivia, true, "Olivia", "Brown");
        using var browser = Browser();
        await TripAsync(browser);

        var last = await ProveNumberAsync(browser);
        last.ShouldNotContain("name=\"Phone\"");
        last.ShouldNotContain("name=\"Password\"");
        last.ShouldNotContain("Type your password");
        var saved = await PostAsync(browser, FinishPath, last, []);

        saved.Headers.Location!.OriginalString.ShouldBe(VisitsPath);
        Cookies(saved, ClientCookie).ShouldNotBeEmpty();
        var card = (await CardsAsync()).ShouldHaveSingleItem();
        (card.Id, card.Email).ShouldBe((known, Olivia));
    }

    [Fact]
    public async Task A_number_on_a_card_with_another_address_is_for_the_salon_to_put_right()
    {
        await CardAsync("Olivia", OliviaPhone, "olivia.work@example.com");
        _google.Account = new GoogleAccount(Olivia, true, "Olivia", "Brown");
        using var browser = Browser();
        await TripAsync(browser);

        var refused = await PostAsync(browser, FinishPath, await ProveNumberAsync(browser), []);

        Cookies(refused, ClientCookie).ShouldBeEmpty();
        WebUtility.HtmlDecode(await refused.Content.ReadAsStringAsync()).ShouldContain("data-testid=\"account-refused\"");
        (await CardsAsync()).ShouldHaveSingleItem().Email.ShouldBe("olivia.work@example.com");
    }

    [Fact]
    public async Task An_address_google_does_not_answer_for_opens_nothing_and_is_proven_by_our_own_code()
    {
        await CardAsync("Olivia", OliviaPhone, "olivia@example.com");
        _google.Account = new GoogleAccount("olivia@example.com", false, "Olivia", "Brown");
        using var browser = Browser();

        var done = await TripAsync(browser);

        done.Headers.Location!.OriginalString.ShouldBe(AccountPath);
        Cookies(done, ClientCookie).ShouldBeEmpty();
        Cookies(done, "salon.account").ShouldBeEmpty();
        var page = await GetAsync(browser, AccountPath);
        page.ShouldContain("value=\"olivia@example.com\"");
        page.ShouldContain("We need to check this email address ourselves.");
        (await GetAsync(browser, AccountPath)).ShouldNotContain("olivia@example.com", Case.Sensitive, "filled in once");
    }

    [Fact]
    public async Task The_platforms_page_sends_the_browser_to_the_salon_of_the_state_and_nowhere_else()
    {
        using var browser = Browser();
        var state = await StartAsync(browser);
        using var platform = Browser(hostName: Platform);

        var forwarded = await platform.GetAsync(Callback(state, ("code", "the code&x=1"), ("next", "https://evil.example")));

        forwarded.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        var target = forwarded.Headers.Location!;
        target.GetLeftPart(UriPartial.Path).ShouldBe($"https://{HostA}{DonePath}");
        QueryHelpers.ParseQuery(target.Query).ToDictionary(p => p.Key, p => p.Value.ToString())
            .ShouldBe(new Dictionary<string, string> { ["state"] = state, ["code"] = "the code&x=1" }, ignoreOrder: true);
        forwarded.Headers.GetValues("Referrer-Policy").ShouldBe(["no-referrer"]);
        forwarded.Headers.CacheControl!.NoStore.ShouldBeTrue();
        _google.Exchanged.ShouldBeEmpty("this page only sends the browser on");

        foreach (var forged in new[] { null, "made-up", state[..^4] + "AAAA", "https://evil.example" })
        {
            (await platform.GetAsync(Callback(forged, ("code", "c")))).StatusCode.ShouldBe(HttpStatusCode.NotFound, forged);
        }
    }

    [Fact]
    public async Task Only_the_browser_that_began_the_trip_can_end_it_and_only_once_and_only_here()
    {
        await CardAsync("Olivia", OliviaPhone, Olivia);
        _google.Account = new GoogleAccount(Olivia, true);
        using var mallory = Browser();
        var theirs = await StartAsync(mallory);

        // A link made from somebody else's trip: with no trip of one's own, and with another one under way.
        using var victim = Browser();
        await RefusedAsync(victim, Done(theirs, "their-code"), "took too long");
        await StartAsync(victim);
        await RefusedAsync(victim, Done(theirs, "their-code"), "took too long");

        // The same trip at another salon.
        using var elsewhere = Browser(hostName: HostB);
        await StartAsync(elsewhere);
        await RefusedAsync(elsewhere, Done(theirs, "their-code"), "took too long");
        _google.Exchanged.ShouldBeEmpty("no code was even looked at");

        (await mallory.GetAsync(Done(theirs, "their-code"))).Headers.Location!.OriginalString.ShouldBe(VisitsPath);
        await PostAsync(mallory, "/my-bookings/sign-out", await GetAsync(mallory, VisitsPath), []);
        await RefusedAsync(mallory, Done(theirs, "their-code"), "took too long");
        _google.Exchanged.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task The_code_goes_to_google_with_the_nonce_and_the_verifier_of_this_trip()
    {
        await CardAsync("Olivia", OliviaPhone, Olivia);
        _google.Account = new GoogleAccount(Olivia, true);
        using var browser = Browser();

        await TripAsync(browser);

        var asked = _google.Asked.ShouldHaveSingleItem();
        var (code, verifier, nonce) = _google.Exchanged.ShouldHaveSingleItem();
        code.ShouldBe("a-code");
        nonce.ShouldBe(asked.Nonce);
        WebEncoders.Base64UrlEncode(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.ASCII.GetBytes(verifier))).ShouldBe(asked.CodeChallenge);
    }

    [Fact]
    public async Task Changing_ones_mind_at_google_and_google_being_down_are_a_sentence_on_the_sign_in_page()
    {
        using var browser = Browser();
        await RefusedAsync(browser, await ThroughPlatformAsync(await StartAsync(browser), ("error", "access_denied")), "You didn't finish signing in with Google.");
        await RefusedAsync(browser, await ThroughPlatformAsync(await StartAsync(browser), ("error", "server_error")), "Google didn't answer as it should.");
        await RefusedAsync(browser, await ThroughPlatformAsync(await StartAsync(browser)), "Google didn't answer as it should.");
        _google.Exchanged.ShouldBeEmpty();

        _google.Account = null;
        await RefusedAsync(browser, await ThroughPlatformAsync(await StartAsync(browser), ("code", "c")), "Google didn't answer as it should.");
        await RefusedAsync(browser, new Uri(DonePath, UriKind.Relative), "took too long");
    }

    [Fact]
    public async Task Only_a_step_of_the_booking_is_kept_as_the_way_back_and_it_survives_a_refusal()
    {
        await CardAsync("Olivia", OliviaPhone, Olivia);
        _google.Account = new GoogleAccount(Olivia, true);
        const string step = "/book/abc/details?start=1&staff=any";
        using var browser = Browser();

        var refused = await browser.GetAsync(await ThroughPlatformAsync(await StartAsync(browser, step), ("error", "access_denied")));
        refused.Headers.Location!.OriginalString.ShouldBe($"{SignInPath}?return={Uri.EscapeDataString(step)}");
        (await TripAsync(browser, back: step)).Headers.Location!.OriginalString.ShouldBe(step);

        using var other = Browser();
        (await TripAsync(other, back: "https://evil.example/book")).Headers.Location!.OriginalString.ShouldBe(VisitsPath);

        _google.Account = new GoogleAccount("new@gmail.com", true);
        using var fresh = Browser();
        (await TripAsync(fresh, back: step)).Headers.Location!.OriginalString.ShouldBe($"{FinishPath}?return={Uri.EscapeDataString(step)}");
    }

    [Fact]
    public async Task The_button_needs_the_anti_forgery_token_and_a_card_opens_in_its_own_salon_only()
    {
        await CardAsync("Olivia", OliviaPhone, Olivia);
        _google.Account = new GoogleAccount(Olivia, true);
        using var browser = Browser(hostName: HostB);
        (await browser.PostAsync(new Uri(StartPath, UriKind.Relative), new FormUrlEncodedContent([]))).StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        (await TripAsync(browser)).Headers.Location!.OriginalString.ShouldBe(FinishPath, "nobody at Warsaw");

        await using var scope = factory.CreateTenantScope(_warsaw.Id);
        (await scope.ServiceProvider.GetRequiredService<SalonDbContext>().Clients.CountAsync()).ShouldBe(0);
    }

    [Fact]
    public async Task As_the_app_is_wired_the_button_leads_to_google_with_the_one_address_of_the_platform_and_presses_are_limited()
    {
        await using var host = HostWith(new() { ["Auth:LoginRateLimit:PermitLimit"] = "2" }, pretend: false);
        using var browser = Browser(host);
        var page = await GetAsync(browser, SignInPath);

        var sent = await PostAsync(browser, StartPath, page, []);

        sent.Headers.Location!.GetLeftPart(UriPartial.Path).ShouldBe("https://accounts.google.com/o/oauth2/v2/auth");
        var query = QueryHelpers.ParseQuery(sent.Headers.Location.Query);
        query["client_id"].ToString().ShouldBe("test-client");
        query["redirect_uri"].ToString().ShouldBe($"https://{Platform}{CallbackPath}");
        sent.Headers.Location.OriginalString.ShouldNotContain("test-secret");
        sent.Headers.Location.OriginalString.ShouldNotContain("studio-20", Case.Insensitive, "the salon is in the sealed state only");
        (await PostAsync(browser, StartPath, page, [])).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await PostAsync(browser, StartPath, page, [])).StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task The_log_names_nobody_and_carries_no_code_and_no_state()
    {
        _google.Account = new GoogleAccount(Olivia, true, "Olivia", "Brown");
        using var browser = Browser();
        var state = await StartAsync(browser);
        await browser.GetAsync(await ThroughPlatformAsync(state, ("code", "very-secret-code")));
        await PostAsync(browser, FinishPath, await GetAsync(browser, FinishPath), NewClient());
        using var again = Browser();
        await TripAsync(again);

        var lines = _log.ToList();
        lines.ShouldContain(l => l.Contains("signed in with Google", StringComparison.Ordinal), "the capture sees our own lines");
        foreach (var secret in new[] { "very-secret-code", state, Olivia, "Olivia", OliviaPhone, "900111", "test-secret", _google.Exchanged.First().Verifier, _google.Exchanged.First().Nonce })
        {
            lines.Where(l => l.Contains(secret, StringComparison.OrdinalIgnoreCase)).ShouldBeEmpty($"'{secret}' is in the log");
        }
    }

    private WebApplicationFactory<Program> HostWith(Dictionary<string, string?> settings, bool pretend = true)
        => factory.WithWebHostBuilder(b =>
        {
            b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Features:TextCodes"] = "false",
                ["Features:ClientPasswords"] = "true",
                ["Features:ClientGoogle"] = "true",
                ["Google:ClientId"] = "test-client",
                ["Google:ClientSecret"] = "test-secret",
            }).AddInMemoryCollection(settings));
            b.ConfigureTestServices(services =>
            {
                if (pretend)
                {
                    services.RemoveAll<IGoogleIdentity>();
                    services.AddSingleton<IGoogleIdentity>(_google);
                }

                services.AddSingleton<ILoggerProvider>(new CapturingLoggerProvider(_log));
            });
        });

    private HttpClient Browser(WebApplicationFactory<Program>? host = null, string hostName = HostA)
    {
        var client = (host ?? _host).CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri($"https://{hostName}") });
        client.DefaultRequestHeaders.Accept.ParseAdd("text/html,application/xhtml+xml");
        return client;
    }

    private IReadOnlyList<EmailMessage> Emails() => _host.Services.GetRequiredService<RecordingEmailSender>().Messages;

    private IReadOnlyList<SmsMessage> Sms() => _host.Services.GetRequiredService<RecordingSmsSender>().Messages;

    private static Dictionary<string, string> NewClient() => new() { ["FirstName"] = "Olivia", ["LastName"] = "Brown", ["Phone"] = "07700 900111" };

    /// <summary>Presses the button; answers with the state that went to Google.</summary>
    private async Task<string> StartAsync(HttpClient browser, string? back = null, bool stay = false)
    {
        var fields = new Dictionary<string, string> { ["Email"] = "typed@example.com", ["Password"] = "typed-already" };
        if (back is not null)
        {
            fields["return"] = back;
        }

        if (stay)
        {
            fields["StaySignedIn"] = "true";
        }

        var sent = await PostAsync(browser, StartPath, await GetAsync(browser, AccountPath), fields);
        sent.StatusCode.ShouldBe(HttpStatusCode.Redirect, await sent.Content.ReadAsStringAsync());
        sent.Headers.Location!.Host.ShouldBe("accounts.google.test");
        Cookies(sent, GoogleSignInTickets.CookieName).ShouldHaveSingleItem();
        return _google.Asked[^1].State;
    }

    /// <summary>What the platform's page answers Google's return with: an address at the salon.</summary>
    private async Task<Uri> ThroughPlatformAsync(string state, params (string Name, string Value)[] fields)
    {
        using var platform = Browser(hostName: Platform);
        var forwarded = await platform.GetAsync(Callback(state, fields));
        forwarded.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        return new Uri(forwarded.Headers.Location!.PathAndQuery, UriKind.Relative);
    }

    /// <summary>The whole trip: the button, Google, the platform's page, the salon.</summary>
    private async Task<HttpResponseMessage> TripAsync(HttpClient browser, string? back = null, bool stay = false)
    {
        var done = await browser.GetAsync(await ThroughPlatformAsync(await StartAsync(browser, back, stay), ("code", "a-code")));
        done.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        return done;
    }

    private static Uri Callback(string? state, params (string Name, string Value)[] fields)
        => new(QueryHelpers.AddQueryString(CallbackPath, fields.Select(f => KeyValuePair.Create(f.Name, (string?)f.Value)).Append(new("state", state))), UriKind.Relative);

    private static Uri Done(string state, string code)
        => new(QueryHelpers.AddQueryString(DonePath, new Dictionary<string, string?> { ["state"] = state, ["code"] = code }), UriKind.Relative);

    private static async Task RefusedAsync(HttpClient browser, Uri address, string sentence)
    {
        using var response = await browser.GetAsync(address);
        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        response.Headers.Location!.OriginalString.ShouldBe(SignInPath);
        Cookies(response, ClientCookie).ShouldBeEmpty();
        (await GetAsync(browser, SignInPath)).ShouldContain(sentence);
    }

    /// <summary>Types the number of <see cref="NewClient"/>, enters the texted code, and answers with the page that finishes.</summary>
    private async Task<string> ProveNumberAsync(HttpClient browser)
    {
        var asked = await PostAsync(browser, FinishPath, await GetAsync(browser, FinishPath), NewClient());
        var codePath = asked.Headers.Location!.OriginalString;
        codePath.ShouldStartWith("/my-bookings/account/mobile/");
        await PostAsync(browser, codePath, await GetAsync(browser, codePath), new() { ["Code"] = SixDigits().Match(Sms()[^1].Body).Value });
        return await GetAsync(browser, FinishPath);
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient browser, string path, string pageWithToken, Dictionary<string, string> fields)
    {
        fields["__RequestVerificationToken"] = IdentityTestClient.AntiForgeryToken(pageWithToken);
        return browser.PostAsync(new Uri(path, UriKind.Relative), new FormUrlEncodedContent(fields));
    }

    private static async Task<string> GetAsync(HttpClient browser, string path)
    {
        using var response = await browser.GetAsync(new Uri(path, UriKind.Relative));
        response.StatusCode.ShouldBe(HttpStatusCode.OK, path);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    private static List<string> Cookies(HttpResponseMessage response, string name)
        => response.Headers.TryGetValues("Set-Cookie", out var values)
            ? [.. values.Where(v => v.StartsWith(name + "=", StringComparison.Ordinal) && !v.StartsWith(name + "=;", StringComparison.Ordinal))]
            : [];

    private async Task<Guid> CardAsync(string firstName, string? phone, string? email)
    {
        await using var scope = factory.CreateTenantScope(_studio.Id);
        return await scope.ServiceProvider.GetRequiredService<IClientService>().CreateAsync(new CreateClientRequest(firstName, "Brown", phone, email));
    }

    private Task<List<Client>> CardsAsync() => ReadAsync(db => db.Clients.AsNoTracking().ToListAsync());

    private async Task<T> ReadAsync<T>(Func<SalonDbContext, Task<T>> read)
    {
        await using var scope = factory.CreateTenantScope(_studio.Id);
        return await read(scope.ServiceProvider.GetRequiredService<SalonDbContext>());
    }

    [GeneratedRegex(@"\b\d{6}\b")]
    private static partial Regex SixDigits();

    /// <summary>Stands in for Google: remembers what it was asked and answers with <see cref="Account"/>.</summary>
    private sealed class PretendGoogle : IGoogleIdentity
    {
        public List<GoogleSignInRequest> Asked { get; } = [];

        public List<(string Code, string Verifier, string Nonce)> Exchanged { get; } = [];

        public GoogleAccount? Account { get; set; }

        public Uri AuthorizeUrl(GoogleSignInRequest request)
        {
            Asked.Add(request);
            return new Uri(QueryHelpers.AddQueryString("https://accounts.google.test/auth", "state", request.State));
        }

        public Task<GoogleAccount?> ExchangeAsync(string code, string codeVerifier, string nonce, CancellationToken cancellationToken = default)
        {
            Exchanged.Add((code, codeVerifier, nonce));
            return Task.FromResult(Account);
        }
    }

    /// <summary>Keeps every log line the host writes, with its values, so a test can read what an operator would.</summary>
    private sealed class CapturingLoggerProvider(ConcurrentQueue<string> lines) : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => new Capture(categoryName, lines);

        public void Dispose()
        {
        }

        private sealed class Capture(string category, ConcurrentQueue<string> lines) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                var values = state is IEnumerable<KeyValuePair<string, object?>> pairs ? string.Join(" | ", pairs.Select(p => $"{p.Key}={p.Value}")) : string.Empty;
                lines.Enqueue($"{logLevel} {category}: {formatter(state, exception)} [{values}] {exception}");
            }
        }
    }
}