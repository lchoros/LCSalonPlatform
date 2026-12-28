using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Salon.Data;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Legal;

/// <summary>
/// The platform's own privacy notice, terms and data processing terms (ADR 0174): on the main address only, for anybody
/// to read, and only once the server's settings say who runs Bookleo. A salon's address keeps its own notice.
/// </summary>
[Collection(SharedDatabase.Name)]
public sealed partial class LegalPageTests(SalonWebApplicationFactory factory) : IAsyncLifetime
{
    private const string Name = "Example Operator Ltd";
    private const string Email = "privacy@operator.example";
    private const string Address = "1 Example Street, Exampleton";
    private const string Agreement = "data-testid=\"signup-agreement\"";

    public async Task InitializeAsync() => await factory.ResetDatabaseAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Theory]
    [InlineData("localhost", "/privacy", "Privacy notice")]
    [InlineData("app.localhost", "/privacy", "Privacy notice")]
    [InlineData("localhost", "/terms", "Terms")]
    [InlineData("localhost", "/data-processing", "Data processing terms")]
    public async Task Anybody_reads_the_page_on_the_main_address(string host, string path, string title)
    {
        using var app = WithOperator(Name, Email, Address);
        using var client = ClientOf(app, host);

        using var response = await client.GetAsync(new Uri(path, UriKind.Relative));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.Contains("X-Robots-Tag").ShouldBeFalse();
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
        html.ShouldContain($"<title>{title} · Bookleo</title>");
        html.ShouldContain($"<link rel=\"canonical\" href=\"https://app.localhost{path}\" />");
        html.ShouldNotContain("noindex");
        html.ShouldContain(Name);
        html.ShouldContain($"href=\"mailto:{Email}\"");
        html.ShouldContain(Address);
        html.ShouldNotContain("Legal.", Case.Sensitive, "a text is missing");
        PlaceholderPattern().IsMatch(html[html.IndexOf("<main", StringComparison.Ordinal)..]).ShouldBeFalse("a placeholder was not filled in");
    }

    [Theory]
    [InlineData("", "")]
    [InlineData(Name, "")]
    [InlineData("", Email)]
    [InlineData("  ", Email)]
    public async Task Without_a_name_and_an_email_there_is_no_page_and_no_link(string name, string email)
    {
        using var app = WithOperator(name, email, Address);
        using var client = ClientOf(app, "localhost");

        foreach (var path in new[] { "/privacy", "/terms", "/data-processing" })
        {
            (await client.GetAsync(new Uri(path, UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.NotFound, path);
        }

        (await GetOkAsync(client, "/")).ShouldNotContain("footer-legal");
        (await GetOkAsync(client, "/signup")).ShouldNotContain(Agreement);
    }

    [Fact]
    public async Task The_repository_names_nobody()
    {
        using var client = factory.ClientFor("localhost");

        (await client.GetAsync(new Uri("/privacy", UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_salons_address_keeps_its_own_notice_and_has_no_terms_of_ours()
    {
        await factory.CreateTenantAsync("studio-20", name: "Studio 20");
        using var app = WithOperator(Name, Email);
        using var client = ClientOf(app, "studio-20.localhost");

        var notice = await GetOkAsync(client, "/privacy");
        notice.ShouldContain("data-testid=\"privacy-notice\"");
        notice.ShouldNotContain(Name);
        notice.ShouldNotContain("footer-legal");
        foreach (var path in new[] { "/terms", "/data-processing" })
        {
            (await client.GetAsync(new Uri(path, UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.NotFound, path);
        }
    }

    [Fact]
    public async Task The_main_addresss_pages_link_to_all_three()
    {
        using var app = WithOperator(Name, Email);
        using var client = ClientOf(app, "localhost");

        foreach (var page in new[] { "/", "/signin", "/signup", "/terms" })
        {
            var html = await GetOkAsync(client, page);
            foreach (var link in new[] { "/privacy", "/terms", "/data-processing" })
            {
                html.ShouldContain($"<a href=\"{link}\" class=\"footer-link\"", Case.Sensitive, page);
            }
        }
    }

    [Fact]
    public async Task The_pages_read_in_polish_too()
    {
        using var app = WithOperator(Name, Email);
        using var client = ClientOf(app, "localhost");
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("pl");

        (await GetOkAsync(client, "/privacy")).ShouldContain("Informacja o prywatności");
        (await GetOkAsync(client, "/terms")).ShouldContain("Regulamin");
        (await GetOkAsync(client, "/data-processing")).ShouldContain("Warunki przetwarzania danych");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Both_steps_of_opening_a_salon_name_the_terms_and_the_salon_keeps_which_version(bool published)
    {
        using var app = published ? WithOperator(Name, Email) : WithOperator("", "");
        using var client = ClientOf(app, "localhost");
        var ask = await GetOkAsync(client, "/signup");
        ShouldNameTheTerms(ask);

        using (await client.PostAsync(new Uri("/signup", UriKind.Relative), Form(ask, new() { ["Email"] = "owner@legal.test" })))
        {
        }

        var message = app.Services.GetRequiredService<RecordingEmailSender>().Messages.ShouldHaveSingleItem();
        var link = new Uri(LinkPattern().Match(message.TextBody!).Value).PathAndQuery;
        var form = await GetOkAsync(client, link);
        ShouldNameTheTerms(form);
        using var made = await client.PostAsync(new Uri("/signup/salon", UriKind.Relative), Form(form, new()
        {
            ["Token"] = Uri.UnescapeDataString(link[(link.IndexOf('=', StringComparison.Ordinal) + 1)..]),
            ["SalonName"] = "Legal Salon",
            ["Slug"] = "legal-salon",
            ["Country"] = "England",
            ["DisplayName"] = "Pat Owner",
            ["Password"] = "Correct-horse-9",
        }));
        made.StatusCode.ShouldBe(HttpStatusCode.Redirect);

        await using var platform = factory.CreateTenantScope(null);
        var tenant = await platform.ServiceProvider.GetRequiredService<SalonDbContext>().Tenants.SingleAsync();
        await using var scope = factory.CreateTenantScope(tenant.Id);
        var kept = await scope.ServiceProvider.GetRequiredService<SalonDbContext>().Settings
            .Where(s => s.Name.StartsWith("SignUpTermsSettings."))
            .OrderBy(s => s.Name).Select(s => s.Name + "=" + s.Value).ToListAsync();
        kept.ShouldBe(published ? ["SignUpTermsSettings.DataProcessingOf=2026-12-28", "SignUpTermsSettings.TermsOf=2026-12-28"] : []);

        void ShouldNameTheTerms(string html)
        {
            html.Contains(Agreement, StringComparison.Ordinal).ShouldBe(published);
            if (published)
            {
                var sentence = html[html.IndexOf(Agreement, StringComparison.Ordinal)..];
                sentence = sentence[..sentence.IndexOf("</p>", StringComparison.Ordinal)];
                sentence.ShouldContain("By opening a salon you agree to the ");
                sentence.ShouldContain("href=\"/terms\"");
                sentence.ShouldContain("href=\"/data-processing\"");
            }
        }
    }

    private static FormUrlEncodedContent Form(string page, Dictionary<string, string> fields)
    {
        fields["__RequestVerificationToken"] = IdentityTestClient.AntiForgeryToken(page);
        return new FormUrlEncodedContent(fields);
    }

    private WebApplicationFactory<Program> WithOperator(string name, string email, string address = "")
        => factory.WithWebHostBuilder(b => b.UseSetting("Operator:Name", name).UseSetting("Operator:Email", email).UseSetting("Operator:PostalAddress", address));

    private static HttpClient ClientOf(WebApplicationFactory<Program> host, string address)
        => host.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri($"https://{address}") });

    private static async Task<string> GetOkAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(new Uri(path, UriKind.Relative));
        response.StatusCode.ShouldBe(HttpStatusCode.OK, path);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    [GeneratedRegex(@"https?://\S+")]
    private static partial Regex LinkPattern();

    [GeneratedRegex(@"\{\d\}")]
    private static partial Regex PlaceholderPattern();
}