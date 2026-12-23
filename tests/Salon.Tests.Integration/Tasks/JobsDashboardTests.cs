using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Salon.Core.Events;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Tasks;

/// <summary>
/// The jobs dashboard for whoever runs the platform (ADR 0143): Hangfire's own pages at <c>/ops/jobs</c>, on the
/// platform's address only, behind the name and password in the server's settings, and read-only. A salon's address
/// never shows it: it lists every salon's jobs.
/// </summary>
[Collection(SharedDatabase.Name)]
public class JobsDashboardTests(SalonWebApplicationFactory factory) : IAsyncLifetime
{
    private const string Platform = "localhost";
    private const string Path = "/ops/jobs";
    private const string Username = "ops";
    private const string Password = "a-long-test-password-123";

    private Tenant _salon = null!;

    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        _salon = await factory.CreateTenantAsync("jobs-salon");
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Without_the_operator_s_name_and_password_the_browser_is_asked_for_them()
    {
        using var host = Configured();
        using var client = ClientOf(host, Platform);

        using var response = await client.GetAsync(Path);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        response.Headers.WwwAuthenticate.ToString().ShouldBe("Basic realm=\"Bookleo operations\", charset=\"UTF-8\"");
        (await response.Content.ReadAsStringAsync()).ShouldNotContain("Hangfire");
    }

    [Fact]
    public async Task A_wrong_password_is_asked_again()
    {
        using var host = Configured();
        using var client = ClientOf(host, Platform);
        client.DefaultRequestHeaders.Authorization = Basic(Username, Password + "x");

        using var response = await client.GetAsync(Path);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task The_operator_sees_the_queue_and_the_recurring_jobs_without_buttons_that_change_them()
    {
        using var host = Configured();
        using var client = ClientOf(host, Platform);
        client.DefaultRequestHeaders.Authorization = Basic(Username, Password);

        using var overview = await client.GetAsync(Path);
        overview.StatusCode.ShouldBe(HttpStatusCode.OK);
        var page = await overview.Content.ReadAsStringAsync();
        page.ShouldContain("Bookleo jobs");
        overview.Headers.CacheControl?.NoStore.ShouldBe(true);

        var recurring = await client.GetStringAsync(Path + "/recurring");
        recurring.ShouldContain("Events.DispatchOutbox");
        recurring.ShouldContain("Notifications.SendReminders");
        // Read-only (ADR 0143): the dashboard shows the jobs but offers nothing that runs or removes one.
        recurring.ShouldNotContain("js-jobs-list-command");
    }

    [Fact]
    public async Task The_operator_sees_how_many_messages_wait_retry_and_gave_up_in_the_outbox()
    {
        // Texts and emails go through the outbox, not as Hangfire jobs (ADR 0007), so the dashboard says how many are
        // waiting, how many failed and will be tried again, and how many gave up after their last try.
        var now = SystemClock.Instance.GetCurrentInstant();
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
            db.OutboxMessages.AddRange(
                Message(now),
                Message(now, attempts: 1, nextAttemptAt: now + Duration.FromMinutes(1)),
                Message(now, attempts: 3, nextAttemptAt: now + Duration.FromMinutes(4)),
                Message(now, attempts: 5, failedAt: now),
                Message(now, attempts: 5, failedAt: now),
                Message(now, attempts: 5, failedAt: now),
                Message(now, processedAt: now));
            await db.SaveChangesAsync();
        }

        using var host = Configured();
        using var client = ClientOf(host, Platform);
        client.DefaultRequestHeaders.Authorization = Basic(Username, Password);

        var page = await client.GetStringAsync(Path);

        Count(page, "Outbox waiting").ShouldBe("1");
        Count(page, "Outbox retrying").ShouldBe("2");
        Count(page, "Outbox given up").ShouldBe("3");
    }

    [Fact]
    public async Task A_salon_s_address_never_shows_it_even_to_the_operator()
    {
        using var host = Configured();
        using var client = ClientOf(host, $"{_salon.Slug}.localhost");
        client.DefaultRequestHeaders.Authorization = Basic(Username, Password);

        using var response = await client.GetAsync(Path);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await response.Content.ReadAsStringAsync()).ShouldNotContain("Hangfire");
    }

    [Theory]
    [InlineData("", "")]
    [InlineData(Username, "")]
    [InlineData(Username, "too-short")]
    public async Task Without_a_name_and_a_long_password_in_the_settings_there_is_no_dashboard(string username, string password)
    {
        using var host = Configured(username, password);
        using var client = ClientOf(host, Platform);
        client.DefaultRequestHeaders.Authorization = Basic(username, password);

        using var response = await client.GetAsync(Path);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    private WebApplicationFactory<Program> Configured(string username = Username, string password = Password)
        => factory.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Ops:Username"] = username,
            ["Ops:Password"] = password,
        })));

    private static HttpClient ClientOf(WebApplicationFactory<Program> host, string hostName)
    {
        var client = host.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri($"https://{hostName}") });
        client.DefaultRequestHeaders.Accept.ParseAdd("text/html,application/xhtml+xml");
        return client;
    }

    private static OutboxMessage Message(Instant now, int attempts = 0, Instant? nextAttemptAt = null, Instant? failedAt = null, Instant? processedAt = null)
        => new()
        {
            EventType = "Tests.Nothing",
            Payload = "{}",
            OccurredAt = now,
            Attempts = attempts,
            NextAttemptAt = nextAttemptAt,
            FailedAt = failedAt,
            ProcessedAt = processedAt,
        };

    /// <summary>The number Hangfire shows in the metric whose description is <paramref name="title"/>.</summary>
    private static string Count(string page, string title)
    {
        // The value is the last number standing alone in a tag before the title, with no other number in between.
        var match = Regex.Match(page, @">\s*(\d+)\s*<[^0-9]{0,300}?" + Regex.Escape(title));
        match.Success.ShouldBeTrue($"no metric called '{title}' on the dashboard");
        return match.Groups[1].Value;
    }

    private static AuthenticationHeaderValue Basic(string username, string password)
        => new("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{username}:{password}")));
}