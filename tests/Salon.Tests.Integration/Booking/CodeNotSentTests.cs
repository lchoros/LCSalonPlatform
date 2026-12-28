using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using NodaTime;
using NodaTime.Text;
using Salon.Api.Contracts.Booking;
using Salon.Core.Booking;
using Salon.Core.Catalog;
using Salon.Core.Messaging;
using Salon.Core.Settings;
using Salon.Core.Staff;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Services.Availability;
using Salon.Services.Settings;
using Salon.Tests.Integration.Clients;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Booking;

/// <summary>
/// A code that cannot be texted for a moment (ADR 0120): the provider throws, the client stays on the page they typed
/// on with a plain sentence and what they typed, the answer is a 503, nothing is left behind that would block or
/// confuse the second try, and the second try works. For the booking's details form, the booking API, the "My
/// bookings" sign-in and the waitlist form; the log names the salon and the flow, never the number or the code.
/// </summary>
[Collection(SharedDatabase.Name)]
public sealed class CodeNotSentTests(SalonWebApplicationFactory factory) : IAsyncLifetime
{
    private const string HostA = "studio-20.localhost";
    private const string HostB = "salon-pl.localhost";
    private const string Phone = "07700 900123";
    private const string PhoneE164 = "+447700900123";
    private const string PolishPhone = "600 700 800";
    private const string PolishPhoneE164 = "+48600700800";
    private const string NotSent = "We could not send your code just now. Please try again in a moment.";
    private const string NotSentPolish = "Nie udało nam się teraz wysłać kodu. Spróbuj ponownie za chwilę.";

    private static readonly System.Text.Json.JsonSerializerOptions Json = new(System.Text.Json.JsonSerializerDefaults.Web);

    private Tenant _studio = null!;
    private Tenant _polish = null!;
    private Guid _annaId;
    private Guid _cutId;
    private Guid _polishCutId;

    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        factory.Sms.Clear();
        _studio = await factory.CreateTenantAsync("studio-20", name: "Studio 20");
        _polish = await factory.CreateTenantAsync("salon-pl", "pl-PL", "PLN", "Salon PL");
        (_annaId, _cutId) = await SeedAsync(_studio.Id, "GBP");
        (_, _polishCutId) = await SeedAsync(_polish.Id, "PLN");
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task The_details_form_says_the_code_was_not_sent_keeps_what_was_typed_and_the_next_try_books()
    {
        using var host = DownFor(1);
        using var client = Browser(host, HostA);
        var start = (await StartsAsync(_studio.Id, _cutId))[0];
        var page = await PageAsync(client, DetailsPath(_cutId, start));

        var failed = await PostAsync(client, $"/book/{_cutId}/details", Fields(start), page);

        failed.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        failed.Headers.RetryAfter.ShouldNotBeNull();
        var html = WebUtility.HtmlDecode(await failed.Content.ReadAsStringAsync());
        html.ShouldContain(NotSent);
        html.ShouldContain("data-testid=\"details-form\"", Case.Sensitive, "the client is still on the form");
        html.ShouldContain("value=\" Olivia \"");
        html.ShouldContain("value=\"Brown\"");
        html.ShouldContain($"value=\"{Phone}\"");
        html.ShouldContain("value=\"Olivia@Example.com\"");
        html.ShouldContain("data-testid=\"marketing-consent\" class", Case.Sensitive);
        html.ShouldContain("checked=\"checked\"", Case.Sensitive, "the tick is kept too");
        html.ShouldContain("data-testid=\"submit-details\"");
        await ShouldBeCleanAsync(_studio.Id);

        // The button again: the code is texted, and it books.
        var sent = await PostAsync(client, $"/book/{_cutId}/details", Fields(start), html);
        sent.StatusCode.ShouldBe(HttpStatusCode.Redirect, await sent.Content.ReadAsStringAsync());
        var verifyPath = sent.Headers.Location!.OriginalString;
        verifyPath.ShouldStartWith("/book/verify/");
        (await RowsAsync(_studio.Id)).ShouldHaveSingleItem().PhoneE164.ShouldBe(PhoneE164);
        var code = host.Services.GetRequiredService<RecordingSmsSender>().LastCodeFor(PhoneE164).ShouldNotBeNull();
        var verifyPage = await PageAsync(client, verifyPath);
        var booked = await PostAsync(client, verifyPath, new() { ["Code"] = code }, verifyPage);
        booked.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        booked.Headers.Location!.OriginalString.ShouldStartWith("/book/done/");
        await InScopeAsync(_studio.Id, async db =>
        {
            var appointment = await db.Appointments.AsNoTracking().SingleAsync();
            (appointment.ServiceId, appointment.Start).ShouldBe((_cutId, start));
            (await db.Clients.AsNoTracking().SingleAsync()).Phone.ShouldBe(PhoneE164);
        });
    }

    [Fact]
    public async Task A_code_that_was_never_sent_does_not_count_against_the_numbers_three_an_hour()
    {
        using var host = DownFor(1);
        using var client = Browser(host, HostA);
        var start = (await StartsAsync(_studio.Id, _cutId))[0];
        var page = await PageAsync(client, DetailsPath(_cutId, start));

        (await PostAsync(client, $"/book/{_cutId}/details", Fields(start), page)).StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        for (var i = 0; i < PhoneVerificationRules.MaxCodesPerPhone; i++)
        {
            var sent = await PostAsync(client, $"/book/{_cutId}/details", Fields(start), page);
            sent.StatusCode.ShouldBe(HttpStatusCode.Redirect, $"code {i + 1} of {PhoneVerificationRules.MaxCodesPerPhone}: {await sent.Content.ReadAsStringAsync()}");
        }

        (await RowsAsync(_studio.Id)).Count.ShouldBe(PhoneVerificationRules.MaxCodesPerPhone);
        host.Services.GetRequiredService<RecordingSmsSender>().Messages.Count.ShouldBe(PhoneVerificationRules.MaxCodesPerPhone);
    }

    [Fact]
    public async Task The_details_form_says_it_in_polish_at_a_polish_salon()
    {
        using var host = DownFor(1);
        using var client = Browser(host, HostB);
        var start = (await StartsAsync(_polish.Id, _polishCutId))[0];
        var page = await PageAsync(client, DetailsPath(_polishCutId, start));

        var failed = await PostAsync(client, $"/book/{_polishCutId}/details", Fields(start, PolishPhone), page);

        failed.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        var html = WebUtility.HtmlDecode(await failed.Content.ReadAsStringAsync());
        html.ShouldContain(NotSentPolish);
        html.ShouldContain($"value=\"{PolishPhone}\"");
        await ShouldBeCleanAsync(_polish.Id);
    }

    [Fact]
    public async Task The_api_answers_a_temporary_problem_and_the_next_start_sends_the_code()
    {
        using var host = DownFor(1);
        using var client = Api(host, HostA);
        var start = (await StartsAsync(_studio.Id, _cutId))[0];
        var request = new StartBookingRequest([new VisitPartRequest(_cutId, _annaId.ToString())], InstantPattern.ExtendedIso.Format(start), "Olivia", "Brown", Phone, "olivia@example.test", false);

        var failed = await client.PostAsJsonAsync(new Uri(BookingApi.Start, UriKind.Relative), request);

        var body = await failed.Content.ReadAsStringAsync();
        failed.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable, body);
        failed.Headers.RetryAfter.ShouldNotBeNull();
        failed.Content.Headers.ContentType!.MediaType.ShouldBe("application/json");
        var problem = System.Text.Json.JsonSerializer.Deserialize<ApiProblem>(body, Json).ShouldNotBeNull();
        problem.Code.ShouldBe("tooManyCodes", "the contract has no word of its own for it yet: the one whose answer is \"show the sentence, keep the form\"");
        problem.Code.ShouldNotBe("validation");
        problem.Message.ShouldBe(NotSent);
        problem.Fields.ShouldBeNull();
        await ShouldBeCleanAsync(_studio.Id);

        var sent = await client.PostAsJsonAsync(new Uri(BookingApi.Start, UriKind.Relative), request);
        sent.StatusCode.ShouldBe(HttpStatusCode.OK, await sent.Content.ReadAsStringAsync());
        var started = (await sent.Content.ReadFromJsonAsync<StartBookingResponse>())!;
        var verificationId = started.VerificationId.ShouldNotBeNull();
        var code = host.Services.GetRequiredService<RecordingSmsSender>().LastCodeFor(PhoneE164).ShouldNotBeNull();
        var verified = await client.PostAsJsonAsync(new Uri(BookingApi.Verify(verificationId), UriKind.Relative), new VerifyRequest(code));
        verified.StatusCode.ShouldBe(HttpStatusCode.OK, await verified.Content.ReadAsStringAsync());
        (await verified.Content.ReadFromJsonAsync<VerifyResponse>())!.AppointmentId.ShouldNotBeNull();
    }

    [Fact]
    public async Task The_api_says_it_in_polish_at_a_polish_salon()
    {
        using var host = DownFor(1);
        using var client = Api(host, HostB);
        var start = (await StartsAsync(_polish.Id, _polishCutId))[0];
        var request = new StartBookingRequest([new VisitPartRequest(_polishCutId, BookingApi.AnyStaff)], InstantPattern.ExtendedIso.Format(start), "Ola", "Nowak", PolishPhone, null, false);

        var failed = await client.PostAsJsonAsync(new Uri(BookingApi.Start, UriKind.Relative), request);

        failed.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable, await failed.Content.ReadAsStringAsync());
        (await failed.Content.ReadFromJsonAsync<ApiProblem>(Json))!.Message.ShouldBe(NotSentPolish);
        await ShouldBeCleanAsync(_polish.Id);
    }

    [Fact]
    public async Task The_my_bookings_sign_in_says_the_code_was_not_sent_keeps_the_number_and_the_next_try_sends_it()
    {
        await VisitSeed.ClientAsync(factory, _studio.Id, "Olivia", "Brown", PhoneE164);
        using var host = DownFor(1);
        using var client = Browser(host, HostA);
        var page = await PageAsync(client, "/my-bookings/sign-in");

        var failed = await PostAsync(client, "/my-bookings/sign-in", new() { ["Phone"] = Phone }, page);

        failed.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        var html = WebUtility.HtmlDecode(await failed.Content.ReadAsStringAsync());
        html.ShouldContain(NotSent);
        html.ShouldContain($"value=\"{Phone}\"");
        html.ShouldContain("data-testid=\"portal-send-code\"");
        (await RowsAsync(_studio.Id)).ShouldBeEmpty("no code row is left that a code could never match");

        var sent = await PostAsync(client, "/my-bookings/sign-in", new() { ["Phone"] = Phone }, html);
        sent.StatusCode.ShouldBe(HttpStatusCode.Redirect, await sent.Content.ReadAsStringAsync());
        sent.Headers.Location!.OriginalString.ShouldStartWith("/my-bookings/code/");
        (await RowsAsync(_studio.Id)).ShouldHaveSingleItem().Purpose.ShouldBe(PhoneVerificationPurpose.ClientPortal);
        host.Services.GetRequiredService<RecordingSmsSender>().LastCodeFor(PhoneE164).ShouldNotBeNull();
    }

    [Fact]
    public async Task The_my_bookings_sign_in_says_it_in_polish_at_a_polish_salon()
    {
        await VisitSeed.ClientAsync(factory, _polish.Id, "Ola", "Nowak", PolishPhoneE164);
        using var host = DownFor(1);
        using var client = Browser(host, HostB);
        var page = await PageAsync(client, "/my-bookings/sign-in");

        var failed = await PostAsync(client, "/my-bookings/sign-in", new() { ["Phone"] = PolishPhone }, page);

        failed.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        WebUtility.HtmlDecode(await failed.Content.ReadAsStringAsync()).ShouldContain(NotSentPolish);
        (await RowsAsync(_polish.Id)).ShouldBeEmpty();
    }

    [Fact]
    public async Task The_waitlist_form_says_the_code_was_not_sent_keeps_what_was_typed_and_the_next_try_sends_it()
    {
        await SaveSettingsAsync(_studio.Id, s => s.PublicWaitlist = true);
        using var host = DownFor(1);
        using var client = Browser(host, HostA);
        var formPath = $"/book/{_cutId}/waitlist";
        var page = await PageAsync(client, formPath);
        var fields = new Dictionary<string, string> { ["FirstName"] = "Olivia", ["LastName"] = "Brown", ["Phone"] = Phone, ["Email"] = "olivia@example.test", ["Note"] = "Mornings only" };

        var failed = await PostAsync(client, formPath, new(fields), page);

        failed.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        var html = WebUtility.HtmlDecode(await failed.Content.ReadAsStringAsync());
        html.ShouldContain(NotSent);
        html.ShouldContain($"value=\"{Phone}\"");
        html.ShouldContain("Mornings only");
        await ShouldBeCleanAsync(_studio.Id);
        await InScopeAsync(_studio.Id, async db => (await db.WaitlistEntries.CountAsync()).ShouldBe(0));

        var sent = await PostAsync(client, formPath, new(fields), html);
        sent.StatusCode.ShouldBe(HttpStatusCode.Redirect, await sent.Content.ReadAsStringAsync());
        sent.Headers.Location!.OriginalString.ShouldStartWith("/book/waitlist/verify/");
        (await RowsAsync(_studio.Id)).ShouldHaveSingleItem().Purpose.ShouldBe(PhoneVerificationPurpose.Waitlist);
    }

    [Fact]
    public async Task The_failure_is_logged_once_with_the_salon_and_the_flow_and_never_the_number_or_the_code()
    {
        var log = new CapturingLoggerProvider();
        using var host = DownFor(1, log);
        using var client = Browser(host, HostA);
        var start = (await StartsAsync(_studio.Id, _cutId))[0];
        var page = await PageAsync(client, DetailsPath(_cutId, start));

        (await PostAsync(client, $"/book/{_cutId}/details", Fields(start), page)).StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);

        var lines = log.Lines.ToList();
        var said = lines.Where(l => l.Contains("could not be sent", StringComparison.Ordinal) && l.Split(": ", 2)[0].Contains(" Salon.Services.", StringComparison.Ordinal)).ToList();
        var line = said.ShouldHaveSingleItem("one line from the service that tried");
        line.ShouldStartWith("Warning ");
        line.ShouldContain(_studio.Id.ToString());
        line.ShouldContain("Purpose=Booking");
        line.ShouldContain("SocketException", Case.Sensitive, "the kind of failure is named");
        lines.ShouldNotContain(l => l.StartsWith("Error ", StringComparison.Ordinal) || l.StartsWith("Critical ", StringComparison.Ordinal), "nothing is logged as an unhandled error");
        foreach (var secret in new[] { "7700900123", Phone, "Olivia", "Brown" })
        {
            lines.Where(l => l.Contains(secret, StringComparison.OrdinalIgnoreCase)).ShouldBeEmpty($"'{secret}' is in the log");
        }
    }

    [Fact]
    public async Task A_code_that_could_not_be_sent_again_leaves_the_first_one_working_and_the_button_ready()
    {
        using var up = factory.WithWebHostBuilder(_ => { });
        using var first = Browser(up, HostA);
        var start = (await StartsAsync(_studio.Id, _cutId))[0];
        var verifyPath = (await PostAsync(first, $"/book/{_cutId}/details", Fields(start), await PageAsync(first, DetailsPath(_cutId, start)))).Headers.Location!.OriginalString;
        var code = up.Services.GetRequiredService<RecordingSmsSender>().LastCodeFor(PhoneE164).ShouldNotBeNull();
        await factory.LetTimePassAsync(_studio.Id, Duration.FromSeconds(61));
        using var host = DownFor(1);
        using var client = Browser(host, HostA);

        (await PostAsync(client, verifyPath + "/again", [], await PageAsync(client, verifyPath))).StatusCode.ShouldBe(HttpStatusCode.Redirect);

        var page = await PageAsync(client, verifyPath);
        page.ShouldContain(NotSent);
        page.ShouldContain("data-ready-in=\"0\"", Case.Sensitive, "no wait for a code that never went");
        (await RowsAsync(_studio.Id)).ShouldHaveSingleItem("and it does not count towards the hour");
        (await PostAsync(client, verifyPath, new() { ["Code"] = code }, page)).Headers.Location!.OriginalString.ShouldStartWith("/book/done/");
    }

    /// <summary>A host whose text provider refuses the first <paramref name="failures"/> texts; the rest reach the host's recording sender.</summary>
    private WebApplicationFactory<Program> DownFor(int failures, ILoggerProvider? log = null)
        => factory.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
        {
            services.RemoveAll<ISmsSender>();
            services.AddSingleton(sp => new FailingSmsSender(sp.GetRequiredService<RecordingSmsSender>(), failures));
            services.AddSingleton<ISmsSender>(sp => sp.GetRequiredService<FailingSmsSender>());
            if (log is not null)
            {
                services.AddSingleton(log);
            }
        }));

    private static HttpClient Browser(WebApplicationFactory<Program> host, string hostName)
    {
        var client = host.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri($"https://{hostName}") });
        client.DefaultRequestHeaders.Accept.ParseAdd("text/html,application/xhtml+xml");
        return client;
    }

    private static HttpClient Api(WebApplicationFactory<Program> host, string hostName)
    {
        var client = host.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri($"https://{hostName}"), HandleCookies = false });
        client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        return client;
    }

    private static string DetailsPath(Guid serviceId, Instant start)
        => $"/book/{serviceId}/details?start={Uri.EscapeDataString(InstantPattern.ExtendedIso.Format(start))}";

    private static Dictionary<string, string> Fields(Instant start, string phone = Phone) => new()
    {
        ["Start"] = InstantPattern.ExtendedIso.Format(start),
        ["FirstName"] = " Olivia ",
        ["LastName"] = "Brown",
        ["Phone"] = phone,
        ["Email"] = "Olivia@Example.com",
        ["MarketingConsent"] = "true",
    };

    private static async Task<string> PageAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(new Uri(path, UriKind.Relative));
        response.StatusCode.ShouldBe(HttpStatusCode.OK, path);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string path, Dictionary<string, string> fields, string pageWithToken)
    {
        fields["__RequestVerificationToken"] = IdentityTestClient.AntiForgeryToken(pageWithToken);
        return await client.PostAsync(new Uri(path, UriKind.Relative), new FormUrlEncodedContent(fields));
    }

    /// <summary>Nothing of the failed try: no code row (so nothing counts against the number), no client, no booking holding the time.</summary>
    private async Task ShouldBeCleanAsync(Guid tenantId)
    {
        await InScopeAsync(tenantId, async db =>
        {
            (await db.PhoneVerifications.CountAsync()).ShouldBe(0, "no code row");
            (await db.Clients.CountAsync()).ShouldBe(0, "no client card");
            (await db.Appointments.CountAsync()).ShouldBe(0, "no booking holds the time");
        });
    }

    private async Task<List<PhoneVerification>> RowsAsync(Guid tenantId)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        return await scope.ServiceProvider.GetRequiredService<SalonDbContext>().PhoneVerifications.AsNoTracking().ToListAsync();
    }

    private async Task<List<Instant>> StartsAsync(Guid tenantId, Guid serviceId)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        var zone = DateTimeZoneProviders.Tzdb[tenantId == _polish.Id ? "Europe/Warsaw" : "Europe/London"];
        var day = SystemClock.Instance.GetCurrentInstant().InZone(zone).Date.PlusDays(1);
        var slots = await scope.ServiceProvider.GetRequiredService<IAvailabilityService>().GetVisitSlotsAsync([serviceId], null, day, day);
        slots.ShouldNotBeEmpty();
        return [.. slots.Select(s => s.Start)];
    }

    private async Task SaveSettingsAsync(Guid tenantId, Action<BookingSettings> change)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        var settings = scope.ServiceProvider.GetRequiredService<ISettingService>();
        var current = await settings.LoadAsync<BookingSettings>();
        change(current);
        await settings.SaveAsync(current);
    }

    private async Task InScopeAsync(Guid tenantId, Func<SalonDbContext, Task> act)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        await act(scope.ServiceProvider.GetRequiredService<SalonDbContext>());
    }

    private async Task<(Guid StaffId, Guid ServiceId)> SeedAsync(Guid tenantId, string currency)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
        var anna = new StaffMember { DisplayName = "Anna", SortOrder = 1, CreatedAt = SystemClock.Instance.GetCurrentInstant() };
        db.StaffMembers.Add(anna);
        foreach (var day in WorkingHoursRules.Week)
        {
            db.WorkingHours.Add(new WorkingHours { StaffMemberId = anna.Id, Day = day, Start = new LocalTime(9, 0), End = new LocalTime(17, 0) });
        }

        var cut = new Service { Name = "Cut", Duration = Duration.FromMinutes(30), Price = 20m, Currency = currency, SortOrder = 1 };
        db.Services.Add(cut);
        await db.SaveChangesAsync();
        return (anna.Id, cut.Id);
    }

    /// <summary>Keeps every log line the host writes, with its values, so a test can read what an operator would.</summary>
    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        public ConcurrentQueue<string> Lines { get; } = new();

        public ILogger CreateLogger(string categoryName) => new Capture(categoryName, Lines);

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