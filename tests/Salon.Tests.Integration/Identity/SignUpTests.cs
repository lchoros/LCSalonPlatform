using System.Collections.Concurrent;
using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NodaTime;
using Salon.Core.Identity;
using Salon.Core.Messaging;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Identity;

/// <summary>
/// Public sign-up on the platform's address, behind <c>Features:SignUp</c>. First the email address, which is proven by
/// a link that works for an hour (ADR 0169); nothing exists before the form behind the link is sent. Then the salon and
/// its owner's login in one form (ADR 0075), for the proven address whatever the browser posts. On a salon's subdomain,
/// or with the flag off, none of the pages exist.
/// </summary>
[Collection(SharedDatabase.Name)]
public partial class SignUpTests(SalonWebApplicationFactory factory) : IAsyncLifetime
{
    private const string BaseHost = "localhost";
    private const string AskPath = "/signup";
    private const string FormPath = "/signup/salon";
    private const string Password = "Correct-horse-9";

    /// <summary>The purpose the links are sealed for; a test that knows it can make an old one.</summary>
    private const string LinkPurpose = "Salon.Identity.SignUpLink.v1";

    public async Task InitializeAsync() => await factory.ResetDatabaseAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Asking_with_an_email_sends_a_link_and_creates_nothing()
    {
        using var client = factory.ClientFor(BaseHost);
        var page = await GetOkAsync(client, AskPath);
        page.ShouldContain("data-testid=\"signup-email-form\"");
        page.ShouldNotContain("name=\"Slug\"", Case.Sensitive, "the first step asks for the email only");
        page.ShouldNotContain("type=\"password\"");
        var email = NewEmail();

        var answer = await AskAsync(client, $" {email} ");

        answer.ShouldContain("data-testid=\"signup-link-sent\"");
        answer.ShouldNotContain(email);
        var message = factory.Emails.Messages.ShouldHaveSingleItem();
        message.To.ShouldBe(email);
        message.Subject.ShouldBe("Bookleo: start your salon");
        LinkIn(message).ShouldStartWith($"https://app.localhost{FormPath}?token=");
        message.HtmlBody.ShouldContain(LinkIn(message));
        message.TextBody.ShouldNotBeNull().ShouldContain("The link works for an hour.");
        await NothingIsCreatedAsync();
    }

    [Fact]
    public async Task The_link_opens_the_form_and_the_owner_signs_in_at_the_new_salons_own_address()
    {
        using var client = factory.ClientFor(BaseHost);
        var email = NewEmail();
        var link = await LinkForAsync(client, email.ToUpperInvariant());

        // Opening it (a mail scanner does too) uses nothing, is not kept and tells no other site its address.
        using (var first = await client.GetAsync(new Uri(link, UriKind.Relative)))
        {
            first.StatusCode.ShouldBe(HttpStatusCode.OK);
            first.Headers.CacheControl?.NoStore.ShouldBe(true);
            first.Headers.GetValues("Referrer-Policy").ShouldBe(["no-referrer"]);
        }

        await NothingIsCreatedAsync();
        var form = await GetOkAsync(client, link);
        form.ShouldContain("data-testid=\"signup-form\"");
        var shown = EmailField().Match(form).Value;
        shown.ShouldContain($"value=\"{email}\"");
        shown.ShouldContain("readonly");
        shown.ShouldNotContain("name=", Case.Sensitive, "the address is shown, not sent");
        TokenField().Count(form).ShouldBe(1);
        form.Split(link[(link.IndexOf('=', StringComparison.Ordinal) + 1)..]).Length.ShouldBe(2, "the link is in the form and in no other address on the page");

        var fields = Fields(" Pilot-Salon ");
        fields["SalonName"] = "Pilot Salon";
        var response = await SendAsync(client, link, fields);

        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        response.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe("/signup/done?salon=pilot-salon");
        var done = await GetOkAsync(client, response.Headers.Location!.OriginalString);
        done.ShouldContain("Pilot Salon is ready");
        done.ShouldContain("href=\"https://pilot-salon.localhost/admin/settings/getting-started\"");

        var tenant = await TenantAsync("pilot-salon");
        (tenant.Name, tenant.TimeZoneId, tenant.Culture, tenant.Currency, tenant.IsActive).ShouldBe(("Pilot Salon", "Europe/London", "en-GB", "GBP", true));
        var owner = await OwnerAsync(tenant.Id);
        (owner.Email, owner.DisplayName, owner.Role, owner.TenantId).ShouldBe((email, "Pat Owner", Role.Owner, tenant.Id));

        // The owner signs in at the salon's own address with what they just chose, and lands on getting started.
        using var salon = factory.ClientFor("pilot-salon.localhost");
        var login = await IdentityTestClient.LoginAsync(salon, email, Password, "/admin/settings/getting-started");
        login.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await GetOkAsync(salon, "/admin/settings/getting-started")).ShouldContain("1 of 8 steps done.");
    }

    [Fact]
    public async Task An_email_added_to_the_posted_form_is_ignored()
    {
        using var client = factory.ClientFor(BaseHost);
        var proven = NewEmail();
        var fields = Fields("proven-salon");
        fields["Email"] = "somebody.else@example.com";

        (await SendAsync(client, await LinkForAsync(client, proven), fields)).StatusCode.ShouldBe(HttpStatusCode.Redirect);

        (await OwnerAsync((await TenantAsync("proven-salon")).Id)).Email.ShouldBe(proven);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("made up")]
    [InlineData("changed")]
    [InlineData("expired")]
    [InlineData("sealed for something else")]
    public async Task A_link_that_does_not_work_says_so_and_creates_nothing(string what)
    {
        using var client = factory.ClientFor(BaseHost);
        var good = await LinkForAsync(client, NewEmail());
        var goodToken = good[(good.IndexOf('=', StringComparison.Ordinal) + 1)..];
        var token = what switch
        {
            "missing" => string.Empty,
            "made up" => "not-a-link",
            "changed" => goodToken[..40] + (goodToken[40] == 'A' ? 'B' : 'A') + goodToken[41..],
            "expired" => Seal(LinkPurpose, DateTimeOffset.UtcNow.AddSeconds(-1)),
            _ => Seal("Salon.Something.Else", DateTimeOffset.UtcNow.AddHours(1)),
        };

        ShouldBeDead(await GetOkAsync(client, $"{FormPath}?token={token}"));

        // The same for a form that was opened in time and sent too late.
        var fields = Fields("late-salon");
        fields["__RequestVerificationToken"] = IdentityTestClient.AntiForgeryToken(await GetOkAsync(client, good));
        fields["Token"] = token;
        using var sent = await client.PostAsync(new Uri(FormPath, UriKind.Relative), new FormUrlEncodedContent(fields));
        sent.StatusCode.ShouldBe(HttpStatusCode.OK);
        ShouldBeDead(await sent.Content.ReadAsStringAsync());
        await NothingIsCreatedAsync();

        static void ShouldBeDead(string html)
        {
            html.ShouldContain("data-testid=\"signup-link-dead\"");
            html.ShouldContain("href=\"/signup\"", Case.Sensitive, "the way to a new link");
            html.ShouldNotContain("data-testid=\"signup-form\"");
        }
    }

    [Fact]
    public async Task An_email_that_signs_in_somewhere_gets_the_same_answer_and_may_start_another_salon()
    {
        var known = NewEmail();
        var studio = await factory.CreateTenantAsync("studio-20", name: "Studio 20");
        await factory.CreateUserAsync(studio.Id, known, Role.Owner);
        using var client = factory.ClientFor(BaseHost);

        var forKnown = await AskAsync(client, known);
        var forUnknown = await AskAsync(client, NewEmail());

        forKnown.ShouldBe(forUnknown);
        factory.Emails.Messages.Count.ShouldBe(2);
        WordsOf(factory.Emails.Messages[0]).ShouldBe(WordsOf(factory.Emails.Messages[1]), "the email does not tell either");
        (await SendAsync(client, PathIn(factory.Emails.Messages[0]), Fields("studio-21"))).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await OwnerAsync((await TenantAsync("studio-21")).Id)).Email.ShouldBe(known);

        static string WordsOf(EmailMessage message) => message.Subject + message.TextBody!.Replace(LinkIn(message), string.Empty, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("", "Enter your email.")]
    [InlineData("not an email", "Enter an email such as name@example.com.")]
    [InlineData("Anna <anna@example.com>", "Enter an email such as name@example.com.")]
    public async Task Something_that_is_no_email_is_refused_on_the_page(string typed, string message)
    {
        using var client = factory.ClientFor(BaseHost);

        using var response = await PostAskAsync(client, typed);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync()).ShouldContain(message);
        factory.Emails.Messages.ShouldBeEmpty();
    }

    [Fact]
    public async Task One_address_gets_three_links_an_hour_and_the_page_does_not_say_when_it_stops()
    {
        using var client = factory.ClientFor(BaseHost);
        var email = NewEmail();
        var answers = new List<string>();
        foreach (var typed in new[] { email, email.ToUpperInvariant(), $" {email}", email, email })
        {
            answers.Add(await AskAsync(client, typed));
        }

        answers.Distinct().ShouldHaveSingleItem();
        factory.Emails.Messages.Count.ShouldBe(3);

        await AskAsync(client, NewEmail());
        factory.Emails.Messages.Count.ShouldBe(4, "another address has a count of its own");
    }

    [Fact]
    public async Task A_mail_server_that_is_down_gives_the_same_answer()
    {
        using var client = factory.ClientFor(BaseHost);
        var usual = await AskAsync(client, NewEmail());
        factory.Emails.Fail = true;

        (await AskAsync(client, NewEmail())).ShouldBe(usual);
    }

    [Fact]
    public async Task Each_step_has_a_limit_for_one_network_address()
    {
        using var limited = factory.WithWebHostBuilder(b => b.ConfigureAppConfiguration(c => c.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Auth:SignUpLinkRateLimit:PermitLimit"] = "2",
            ["Auth:SignUpFormRateLimit:PermitLimit"] = "3",
        })));
        using var client = ClientOf(limited);
        var antiForgery = IdentityTestClient.AntiForgeryToken(await GetOkAsync(client, AskPath));

        (await StatusesAsync(AskPath, 3, () => new() { ["Email"] = NewEmail() }))
            .ShouldBe([HttpStatusCode.Redirect, HttpStatusCode.Redirect, HttpStatusCode.TooManyRequests]);
        (await StatusesAsync(FormPath, 4, () => Fields("never-made")))
            .ShouldBe([HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.TooManyRequests], "counted apart from the first step");

        async Task<List<HttpStatusCode>> StatusesAsync(string path, int times, Func<Dictionary<string, string>> fields)
        {
            var statuses = new List<HttpStatusCode>();
            for (var i = 0; i < times; i++)
            {
                var sent = fields();
                sent["__RequestVerificationToken"] = antiForgery;
                using var response = await client.PostAsync(new Uri(path, UriKind.Relative), new FormUrlEncodedContent(sent));
                statuses.Add(response.StatusCode);
            }

            return statuses;
        }
    }

    [Fact]
    public async Task The_same_form_sent_twice_makes_one_salon()
    {
        using var client = factory.ClientFor(BaseHost);
        var link = await LinkForAsync(client, NewEmail());

        var first = await SendAsync(client, link, Fields("twice-salon"));
        var again = await SendAsync(client, link, Fields("twice-salon"));

        first.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe("/signup/done?salon=twice-salon");
        again.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe("/signup/done?salon=twice-salon");
        await ShouldHaveSalonsAsync(1);
    }

    [Fact]
    public async Task The_same_form_sent_twice_at_the_same_moment_makes_one_salon()
    {
        using var client = factory.ClientFor(BaseHost);
        var link = await LinkForAsync(client, NewEmail());
        var fields = await FilledAsync(client, link, Fields("fast-salon"));

        var both = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => client.PostAsync(new Uri(FormPath, UriKind.Relative), new FormUrlEncodedContent(fields))));

        both.Select(r => r.Headers.Location?.OriginalString).ShouldAllBe(l => l == "/signup/done?salon=fast-salon");
        await ShouldHaveSalonsAsync(1);
    }

    [Fact]
    public async Task One_link_may_start_two_salons_with_two_addresses()
    {
        using var client = factory.ClientFor(BaseHost);
        var link = await LinkForAsync(client, NewEmail());

        (await SendAsync(client, link, Fields("chain-north"))).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await SendAsync(client, link, Fields("chain-south"))).StatusCode.ShouldBe(HttpStatusCode.Redirect);

        await ShouldHaveSalonsAsync(2);
    }

    [Fact]
    public async Task An_address_that_is_somebody_elses_or_an_older_salon_of_ones_own_is_taken()
    {
        var email = NewEmail();
        var older = await factory.CreateTenantAsync("older-salon", name: "Older Salon");
        await factory.CreateUserAsync(older.Id, email, Role.Owner);
        await using (var scope = factory.CreateTenantScope(null))
        {
            var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
            (await db.Tenants.SingleAsync()).CreatedAt = SystemClock.Instance.GetCurrentInstant() - Duration.FromHours(2);
            await db.SaveChangesAsync();
        }

        var strangers = await factory.CreateTenantAsync("strangers-salon", name: "Strangers Salon");
        await factory.CreateUserAsync(strangers.Id, NewEmail(), Role.Owner);
        await factory.CreateUserAsync(strangers.Id, email, Role.Staff);
        using var client = factory.ClientFor(BaseHost);
        var link = await LinkForAsync(client, email);

        foreach (var slug in new[] { "older-salon", "strangers-salon" })
        {
            using var response = await SendAsync(client, link, Fields(slug));
            response.StatusCode.ShouldBe(HttpStatusCode.OK, slug);
            var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
            html.ShouldContain("That web address is taken. Pick another.");
            html.ShouldNotContain("Older Salon");
            html.ShouldNotContain("Strangers Salon", Case.Sensitive, "the refused form is still the platform's page");
        }

        await ShouldHaveSalonsAsync(2);
    }

    [Fact]
    public async Task Poland_sets_the_zone_the_language_and_the_currency()
    {
        using var client = factory.ClientFor(BaseHost);

        (await SendAsync(client, await LinkForAsync(client, NewEmail()), Fields("salon-pl", country: "Poland"))).StatusCode.ShouldBe(HttpStatusCode.Redirect);

        var tenant = await TenantAsync("salon-pl");
        (tenant.TimeZoneId, tenant.Culture, tenant.Currency).ShouldBe(("Europe/Warsaw", "pl-PL", "PLN"));
    }

    [Fact]
    public async Task A_taken_or_reserved_address_or_a_weak_password_is_refused_and_nothing_is_created()
    {
        await factory.CreateTenantAsync("studio-20", name: "Studio 20");
        using var client = factory.ClientFor(BaseHost);
        var link = await LinkForAsync(client, NewEmail());

        await ShouldSayAsync(Fields("Studio-20"), "That web address is taken. Pick another.");
        await ShouldSayAsync(Fields("admin"), "That web address is taken. Pick another.");
        await ShouldSayAsync(Fields("x!"), "letters, digits and hyphens");
        await ShouldSayAsync(Fields("fine-salon", password: "short"), "Use at least 8 characters.");

        await ShouldHaveSalonsAsync(1);
        await using var scope = factory.CreateTenantScope(null);
        (await scope.ServiceProvider.GetRequiredService<SalonDbContext>().Users.IgnoreQueryFilters().CountAsync()).ShouldBe(0, "no owner was written for a refused form");

        async Task ShouldSayAsync(Dictionary<string, string> fields, string message)
        {
            using var response = await SendAsync(client, link, fields);
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
            html.ShouldContain(message);
            // The form can be corrected and sent again: the link is still in it.
            html.ShouldContain("name=\"Token\"");
            html.ShouldContain("value=\"A Salon\"");
        }
    }

    [Fact]
    public async Task The_email_and_the_pages_read_in_polish_too()
    {
        using var client = factory.ClientFor(BaseHost);
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("pl");

        (await AskAsync(client, NewEmail())).ShouldContain("Sprawdź skrzynkę");

        var message = factory.Emails.Messages.ShouldHaveSingleItem();
        message.Subject.ShouldBe("Bookleo: załóż swój salon");
        message.TextBody.ShouldNotBeNull().ShouldContain("Link działa przez godzinę.");
        (await GetOkAsync(client, PathIn(message))).ShouldContain("Załóż swój salon");
        (await GetOkAsync(client, FormPath)).ShouldContain("Ten link nie działa");
    }

    [Fact]
    public async Task Neither_the_link_nor_the_email_reaches_the_log()
    {
        using var lines = new RecordingLog();
        using var logged = factory.WithWebHostBuilder(b => b.ConfigureLogging(l => l.AddProvider(lines)));
        using var client = ClientOf(logged);
        var emails = logged.Services.GetRequiredService<RecordingEmailSender>();
        var email = NewEmail();
        await AskAsync(client, email);
        var link = PathIn(emails.Messages.ShouldHaveSingleItem());
        (await SendAsync(client, link, Fields("quiet-salon"))).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        await GetOkAsync(client, link + "x");
        emails.Fail = true;
        await AskAsync(client, email);

        lines.Text.ShouldNotBeEmpty();
        var all = string.Join('\n', lines.Text);
        all.ShouldNotContain(link[(link.IndexOf('=', StringComparison.Ordinal) + 1)..]);
        all.ShouldNotContain(email, Case.Insensitive);
    }

    [Theory]
    [InlineData(AskPath)]
    [InlineData(FormPath)]
    [InlineData("/signup/done?salon=studio-20")]
    public async Task On_a_salons_own_address_or_with_the_flag_off_the_page_does_not_exist(string path)
    {
        await factory.CreateTenantAsync("studio-20", name: "Studio 20");
        using (var salon = factory.ClientFor("studio-20.localhost"))
        {
            (await salon.GetAsync(new Uri(path, UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        }

        using var derived = factory.WithWebHostBuilder(b => b.UseSetting("Features:SignUp", "false"));
        using var off = ClientOf(derived);
        (await off.GetAsync(new Uri(path, UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    private static HttpClient ClientOf(WebApplicationFactory<Program> host)
        => host.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri($"https://{BaseHost}") });

    private static string NewEmail() => $"owner@{Guid.NewGuid():N}.test";

    private static Dictionary<string, string> Fields(string slug, string country = "England", string password = Password) => new()
    {
        ["SalonName"] = "A Salon",
        ["Slug"] = slug,
        ["Country"] = country,
        ["DisplayName"] = "Pat Owner",
        ["Password"] = password,
    };

    private string Seal(string purpose, DateTimeOffset until)
        => factory.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector(purpose).ToTimeLimitedDataProtector().Protect("owner@example.test", until);

    private async Task NothingIsCreatedAsync()
    {
        await using var scope = factory.CreateTenantScope(null);
        var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
        (await db.Tenants.CountAsync()).ShouldBe(0);
        (await db.Users.IgnoreQueryFilters().CountAsync()).ShouldBe(0);
    }

    private async Task ShouldHaveSalonsAsync(int count)
    {
        await using var scope = factory.CreateTenantScope(null);
        (await scope.ServiceProvider.GetRequiredService<SalonDbContext>().Tenants.CountAsync()).ShouldBe(count);
    }

    private async Task<Tenant> TenantAsync(string slug)
    {
        await using var scope = factory.CreateTenantScope(null);
        return await scope.ServiceProvider.GetRequiredService<SalonDbContext>().Tenants.SingleAsync(t => t.Slug == slug);
    }

    private async Task<User> OwnerAsync(Guid tenantId)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        return await scope.ServiceProvider.GetRequiredService<SalonDbContext>().Users.SingleAsync();
    }

    private static async Task<HttpResponseMessage> PostAskAsync(HttpClient client, string email)
        => await client.PostAsync(new Uri(AskPath, UriKind.Relative), new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Email"] = email,
            ["__RequestVerificationToken"] = IdentityTestClient.AntiForgeryToken(await GetOkAsync(client, AskPath)),
        }));

    /// <summary>Asks for a link and returns the page that answers, reached by the redirect.</summary>
    private static async Task<string> AskAsync(HttpClient client, string email)
    {
        using var response = await PostAskAsync(client, email);
        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        return await GetOkAsync(client, response.Headers.Location.ShouldNotBeNull().OriginalString);
    }

    private async Task<string> LinkForAsync(HttpClient client, string email)
    {
        await AskAsync(client, email);
        return PathIn(factory.Emails.Messages[^1]);
    }

    private static string LinkIn(EmailMessage message) => LinkPattern().Match(message.TextBody.ShouldNotBeNull()).Value;

    private static string PathIn(EmailMessage message) => new Uri(LinkIn(message)).PathAndQuery;

    /// <summary>The fields with what the page behind the link puts in the form: its anti-forgery token and the link itself.</summary>
    private static async Task<Dictionary<string, string>> FilledAsync(HttpClient client, string link, Dictionary<string, string> fields)
    {
        var form = await GetOkAsync(client, link);
        fields["__RequestVerificationToken"] = IdentityTestClient.AntiForgeryToken(form);
        fields["Token"] = TokenField().Match(form).Groups["token"].Value;
        return fields;
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, string link, Dictionary<string, string> fields)
        => await client.PostAsync(new Uri(FormPath, UriKind.Relative), new FormUrlEncodedContent(await FilledAsync(client, link, fields)));

    private static async Task<string> GetOkAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(new Uri(path, UriKind.Relative));
        response.StatusCode.ShouldBe(HttpStatusCode.OK, path);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    [GeneratedRegex(@"https?://\S+")]
    private static partial Regex LinkPattern();

    [GeneratedRegex("<input[^>]*name=\"Token\"[^>]*value=\"(?<token>[^\"]+)\"")]
    private static partial Regex TokenField();

    [GeneratedRegex("<input[^>]*id=\"Email\"[^>]*>")]
    private static partial Regex EmailField();

    private sealed class RecordingLog : ILoggerProvider, ILogger
    {
        private readonly ConcurrentQueue<string> _lines = new();

        public IReadOnlyCollection<string> Text => _lines;

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => _lines.Enqueue($"{formatter(state, exception)} {exception}");

        public void Dispose()
        {
        }
    }
}