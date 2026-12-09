using System.Collections.Concurrent;
using System.Data.Common;
using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Salon.Core.Appointments;
using Salon.Core.Clients;
using Salon.Core.Identity;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Clients;

/// <summary>
/// The back office's client list (ADR 0124): pages of twenty through the shared pager with the total, the search and
/// the page in the address, A–Z by last name then first name with the id as the tie-break, a "recent visit first"
/// order, and on each row the day of the client's latest completed visit in the salon's zone. Counted and cut in the
/// database; another salon's clients are neither listed nor counted.
/// </summary>
[Collection(SharedDatabase.Name)]
public partial class ClientListTests(SalonWebApplicationFactory factory) : IAsyncLifetime
{
    private const string ListPath = "/admin/clients";
    private const string Host = "studio-20.localhost";
    private const int PageSize = 20;

    private Tenant _studio = null!;
    private Tenant _other = null!;

    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        _studio = await factory.CreateTenantAsync("studio-20", name: "Studio 20");
        _other = await factory.CreateTenantAsync("salon-pl", "pl-PL", "PLN", "Salon PL");
    }

    public Task DisposeAsync() => Task.CompletedTask;

    /// <summary>25 Browns and 20 Smiths: 45 clients, three pages of twenty.</summary>
    private static readonly string[] FortyFive =
        [.. Enumerable.Range(1, 25).Select(i => $"Brown{i:00}"), .. Enumerable.Range(1, 20).Select(i => $"Smith{i:00}")];

    [Fact]
    public async Task Forty_five_clients_come_in_pages_of_twenty_in_name_order_without_repeats()
    {
        await AddClientsAsync(_studio.Id, FortyFive.Select(last => ("Ann", last)));
        using var owner = await factory.SignedInClientAsync(Host, _studio.Id, Role.Owner);

        var first = await GetAsync(owner, ListPath);
        Names(first).ShouldBe(FortyFive.Take(PageSize).Select(l => "Ann " + l));
        Pager(first).ShouldBe(("1 to 20 of 45", "/admin/clients?page=2"));
        first.ShouldNotContain("data-testid=\"pager-previous\"");
        first.ShouldNotContain("data-testid=\"client-phone\"", Case.Sensitive, "no number, no bare dash beside the last visit");

        var second = await GetAsync(owner, ListPath + "?page=2");
        Names(second).ShouldBe(FortyFive.Skip(PageSize).Take(PageSize).Select(l => "Ann " + l));
        Pager(second).ShouldBe(("21 to 40 of 45", "/admin/clients?page=3"));
        second.ShouldContain("href=\"/admin/clients\" rel=\"prev\"", Case.Sensitive, "page 1 is the bare address");

        var third = await GetAsync(owner, ListPath + "?page=3");
        Names(third).ShouldBe(FortyFive.Skip(2 * PageSize).Select(l => "Ann " + l));
        third.ShouldContain("41 to 45 of 45");
        third.ShouldNotContain("data-testid=\"pager-next\"");

        Ids(first).Concat(Ids(second)).Concat(Ids(third)).Distinct().Count().ShouldBe(45, "every client once, none twice");
    }

    [Theory]
    [InlineData("?page=99", "41 to 45 of 45")]
    [InlineData("?page=0", "1 to 20 of 45")]
    [InlineData("?page=-3", "1 to 20 of 45")]
    [InlineData("?page=two", "1 to 20 of 45")]
    public async Task A_page_that_does_not_exist_shows_the_nearest_one_that_does(string address, string summary)
    {
        await AddClientsAsync(_studio.Id, FortyFive.Select(last => ("Ann", last)));
        using var owner = await factory.SignedInClientAsync(Host, _studio.Id, Role.Owner);

        var page = await GetAsync(owner, ListPath + address);

        page.ShouldContain(summary);
        Names(page).ShouldNotBeEmpty();
    }

    [Fact]
    public async Task Namesakes_are_split_across_pages_by_id_without_repeats()
    {
        await AddClientsAsync(_studio.Id, Enumerable.Range(0, 22).Select(_ => ("Ann", "Same")));
        using var owner = await factory.SignedInClientAsync(Host, _studio.Id, Role.Owner);

        var first = Ids(await GetAsync(owner, ListPath));
        var second = Ids(await GetAsync(owner, ListPath + "?page=2"));

        first.Count.ShouldBe(PageSize);
        second.Count.ShouldBe(2);
        first.Intersect(second).ShouldBeEmpty();
        first.Concat(second).ShouldBe((await IdsInDatabaseOrderAsync(_studio.Id)).ToList(), "a stable order: the id breaks the tie");
    }

    [Fact]
    public async Task A_search_narrows_the_list_and_pages_with_the_search_kept_in_the_address()
    {
        await AddClientsAsync(_studio.Id, FortyFive.Select(last => ("Ann", last)));
        using var owner = await factory.SignedInClientAsync(Host, _studio.Id, Role.Owner);

        var first = await GetAsync(owner, ListPath + "?q=brown");
        Names(first).ShouldBe(FortyFive.Take(PageSize).Select(l => "Ann " + l));
        Pager(first).ShouldBe(("1 to 20 of 25", "/admin/clients?q=brown&page=2"));

        var second = await GetAsync(owner, ListPath + "?q=brown&page=2");
        Names(second).ShouldBe(FortyFive.Skip(PageSize).Take(5).Select(l => "Ann " + l));
        second.ShouldContain("21 to 25 of 25");
        second.ShouldContain("value=\"brown\"", Case.Sensitive, "the field keeps the search");

        var one = await GetAsync(owner, ListPath + "?q=smith07");
        Names(one).ShouldBe(["Ann Smith07"]);
        one.ShouldNotContain("data-testid=\"pager\"", Case.Sensitive, "one page needs no pager");
    }

    [Fact]
    public async Task The_last_visit_is_the_latest_completed_visit_on_the_salons_calendar_day()
    {
        var (staffId, serviceId) = await VisitSeed.SalonAsync(factory, _studio.Id);
        var olivia = await VisitSeed.ClientAsync(factory, _studio.Id, "Olivia", "Brown");
        var noah = await VisitSeed.ClientAsync(factory, _studio.Id, "Noah", "Patel");
        var now = SystemClock.Instance.GetCurrentInstant();

        // 23:30 UTC in July is 00:30 the next morning in London (BST).
        await VisitSeed.AppointmentAsync(factory, _studio.Id, olivia, staffId, serviceId, Instant.FromUtc(2026, 7, 14, 23, 30), AppointmentStatus.Completed);
        await VisitSeed.AppointmentAsync(factory, _studio.Id, olivia, staffId, serviceId, Instant.FromUtc(2026, 3, 2, 10, 0), AppointmentStatus.Completed);
        // Later, but none of these took place: cancelled, missed, or still ahead.
        await VisitSeed.AppointmentAsync(factory, _studio.Id, olivia, staffId, serviceId, Instant.FromUtc(2026, 8, 20, 10, 0), AppointmentStatus.CancelledBySalon);
        await VisitSeed.AppointmentAsync(factory, _studio.Id, olivia, staffId, serviceId, Instant.FromUtc(2026, 9, 1, 10, 0), AppointmentStatus.NoShow);
        await VisitSeed.AppointmentAsync(factory, _studio.Id, olivia, staffId, serviceId, now.Plus(Duration.FromDays(7)), AppointmentStatus.Booked);
        // Noah only ever cancelled.
        await VisitSeed.AppointmentAsync(factory, _studio.Id, noah, staffId, serviceId, Instant.FromUtc(2026, 8, 1, 10, 0), AppointmentStatus.CancelledByClient);
        using var owner = await factory.SignedInClientAsync(Host, _studio.Id, Role.Owner);

        var page = await GetAsync(owner, ListPath);

        LastVisit(page, "Olivia Brown").ShouldBe("15/07/2026");
        LastVisit(page, "Noah Patel").ShouldBe("—");
    }

    [Fact]
    public async Task Recent_visit_first_puts_the_latest_visit_at_the_top_and_clients_without_one_last_by_name()
    {
        var (staffId, serviceId) = await VisitSeed.SalonAsync(factory, _studio.Id);
        var amy = await VisitSeed.ClientAsync(factory, _studio.Id, "Amy", "Adams");
        await VisitSeed.ClientAsync(factory, _studio.Id, "Ben", "Baker");
        var cat = await VisitSeed.ClientAsync(factory, _studio.Id, "Cat", "Cole");
        await VisitSeed.ClientAsync(factory, _studio.Id, "Dan", "Ames");
        await VisitSeed.AppointmentAsync(factory, _studio.Id, amy, staffId, serviceId, Instant.FromUtc(2026, 5, 1, 10, 0), AppointmentStatus.Completed);
        await VisitSeed.AppointmentAsync(factory, _studio.Id, cat, staffId, serviceId, Instant.FromUtc(2026, 6, 1, 10, 0), AppointmentStatus.Completed);
        await VisitSeed.AppointmentAsync(factory, _studio.Id, amy, staffId, serviceId, Instant.FromUtc(2026, 7, 1, 10, 0), AppointmentStatus.CancelledByClient);
        using var owner = await factory.SignedInClientAsync(Host, _studio.Id, Role.Owner);

        var byName = await GetAsync(owner, ListPath);
        Names(byName).ShouldBe(["Amy Adams", "Dan Ames", "Ben Baker", "Cat Cole"]);
        Tile(byName, "name").ShouldContain("aria-current=\"true\"");
        Tile(byName, "recent").ShouldContain("href=\"/admin/clients?sort=recent\"");

        var recent = await GetAsync(owner, ListPath + "?sort=recent");
        Names(recent).ShouldBe(["Cat Cole", "Amy Adams", "Dan Ames", "Ben Baker"]);
        Tile(recent, "recent").ShouldContain("aria-current=\"true\"");
        Tile(recent, "name").ShouldContain("href=\"/admin/clients\"");
        recent.ShouldContain("<input type=\"hidden\" name=\"sort\" value=\"recent\"", Case.Sensitive, "a search keeps the order");

        var searched = await GetAsync(owner, ListPath + "?q=a&sort=recent");
        Tile(searched, "name").ShouldContain("href=\"/admin/clients?q=a\"");
        Names(searched).ShouldBe(["Amy Adams", "Dan Ames"]);
    }

    [Fact]
    public async Task The_order_choice_pages_with_the_order_kept_in_the_address()
    {
        await AddClientsAsync(_studio.Id, FortyFive.Select(last => ("Ann", last)));
        using var owner = await factory.SignedInClientAsync(Host, _studio.Id, Role.Owner);

        var first = await GetAsync(owner, ListPath + "?sort=recent");

        Pager(first).ShouldBe(("1 to 20 of 45", "/admin/clients?sort=recent&page=2"));
        Names(first).ShouldBe(FortyFive.Take(PageSize).Select(l => "Ann " + l), "nobody has a visit: by name");
    }

    [Fact]
    public async Task Another_salons_clients_are_neither_listed_nor_counted()
    {
        await AddClientsAsync(_studio.Id, FortyFive.Take(21).Select(last => ("Ann", last)));
        await AddClientsAsync(_other.Id, Enumerable.Range(1, 30).Select(i => ("Ola", $"Brown{i:00}")));
        using var owner = await factory.SignedInClientAsync(Host, _studio.Id, Role.Owner);

        var first = await GetAsync(owner, ListPath);
        Pager(first).ShouldBe(("1 to 20 of 21", "/admin/clients?page=2"));
        first.ShouldNotContain("Ola ");

        var searched = await GetAsync(owner, ListPath + "?q=brown&page=2");
        searched.ShouldContain("21 to 21 of 21");
        Names(searched).ShouldBe(["Ann Brown21"]);
    }

    [Fact]
    public async Task The_empty_states_stay_as_they_were()
    {
        using var owner = await factory.SignedInClientAsync(Host, _studio.Id, Role.Owner);

        var empty = await GetAsync(owner, ListPath);
        empty.ShouldContain("No clients yet. Add the first one.");
        empty.ShouldNotContain("data-testid=\"pager\"");
        empty.ShouldNotContain("data-testid=\"filter-tiles\"", Case.Sensitive, "nothing to order yet");

        await AddClientsAsync(_studio.Id, [("Ann", "Brown01")]);
        var none = await GetAsync(owner, ListPath + "?q=zzz");
        none.ShouldContain("No clients match “zzz”.");
        none.ShouldNotContain("data-testid=\"client-row\"");
    }

    [Fact]
    public async Task The_list_is_in_Polish_for_a_Polish_salon()
    {
        await AddClientsAsync(_other.Id, Enumerable.Range(1, 21).Select(i => ("Ola", $"Nowak{i:00}")));
        using var owner = await factory.SignedInClientAsync("salon-pl.localhost", _other.Id, Role.Owner);

        var page = await GetAsync(owner, ListPath);

        page.ShouldContain("Kolejność");
        page.ShouldContain("Najpierw ostatnie wizyty");
        page.ShouldContain("1–20 z 21");
    }

    [Fact]
    public async Task A_login_without_Clients_View_is_refused()
    {
        await AddClientsAsync(_studio.Id, FortyFive.Select(last => ("Ann", last)));
        using var staff = await factory.SignedInClientAsync(Host, _studio.Id, Role.Staff);

        foreach (var path in new[] { ListPath, ListPath + "?page=2", ListPath + "?q=brown&sort=recent" })
        {
            var denied = await staff.GetAsync(new Uri(path, UriKind.Relative));
            denied.StatusCode.ShouldBe(HttpStatusCode.Redirect, path);
            denied.Headers.Location.ShouldNotBeNull().AbsolutePath.ShouldBe("/account/denied");
        }
    }

    /// <summary>
    /// No query per row: the page's rows and their last visits are one statement, the count another, however many
    /// clients and visits there are.
    /// </summary>
    [Fact]
    public async Task One_statement_reads_the_rows_with_their_last_visits_whatever_the_number_of_rows()
    {
        var (staffId, serviceId) = await VisitSeed.SalonAsync(factory, _studio.Id);
        await AddClientsAsync(_studio.Id, FortyFive.Select(last => ("Ann", last)));
        await using (var scope = factory.CreateTenantScope(_studio.Id))
        {
            var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
            foreach (var (clientId, index) in (await db.Clients.Select(c => c.Id).ToListAsync()).Select((id, i) => (id, i)))
            {
                var start = Instant.FromUtc(2026, 6, 1, 10, 0).Plus(Duration.FromDays(index));
                db.Appointments.Add(new Appointment
                {
                    TenantId = _studio.Id,
                    ClientId = clientId,
                    StaffMemberId = staffId,
                    ServiceId = serviceId,
                    Start = start,
                    End = start.Plus(Duration.FromMinutes(30)),
                    Status = AppointmentStatus.Completed,
                    Source = AppointmentSource.Admin,
                    PriceAmount = 20m,
                    Currency = "GBP",
                    DurationMinutes = 30,
                    CreatedAt = start,
                });
            }

            await db.SaveChangesAsync();
        }

        var recorder = new CommandRecorder();
        await using var host = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.ConfigureDbContext<SalonDbContext>(options => options.AddInterceptors(recorder))));
        await factory.CreateUserAsync(_studio.Id, "owner@counted.local", Role.Owner);
        using var owner = host.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri($"https://{Host}") });
        (await IdentityTestClient.LoginAsync(owner, "owner@counted.local", IdentityTestClient.Password)).StatusCode.ShouldBe(HttpStatusCode.Redirect);

        foreach (var path in new[] { ListPath, ListPath + "?sort=recent&page=2" })
        {
            recorder.Clear();
            var page = await GetAsync(owner, path);
            Names(page).Count.ShouldBe(PageSize);

            var reads = recorder.Commands.Where(c => c.Contains("salon.clients", StringComparison.Ordinal)).ToList();
            reads.Count.ShouldBe(2, $"{path}: a count and the page\n{string.Join("\n---\n", reads)}");
            recorder.Commands.Count(c => c.Contains("salon.appointments", StringComparison.Ordinal)).ShouldBe(1, $"{path}: the last visits come with the rows");
            reads.Single(c => c.Contains("salon.appointments", StringComparison.Ordinal)).ShouldContain("LIMIT");
        }
    }

    private async Task AddClientsAsync(Guid tenantId, IEnumerable<(string First, string Last)> names)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
        var now = SystemClock.Instance.GetCurrentInstant();
        foreach (var (first, last) in names)
        {
            db.Clients.Add(new Client { FirstName = first, LastName = last, CreatedAt = now, UpdatedAt = now });
        }

        await db.SaveChangesAsync();
    }

    private async Task<IEnumerable<Guid>> IdsInDatabaseOrderAsync(Guid tenantId)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        return await scope.ServiceProvider.GetRequiredService<SalonDbContext>().Clients.OrderBy(c => c.Id).Select(c => c.Id).ToListAsync();
    }

    /// <summary>The page as text: entities decoded, so "–" and "“" read as typed.</summary>
    private static async Task<string> GetAsync(HttpClient client, string path)
    {
        var response = await client.GetAsync(new Uri(path, UriKind.Relative));
        response.StatusCode.ShouldBe(HttpStatusCode.OK, path);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    private static List<string> Rows(string html) => [.. RowPattern().Matches(html).Select(m => m.Groups[1].Value)];

    private static List<string> Names(string html)
        => [.. Rows(html).Select(r => NamePattern().Match(r)).Select(m => m.Success ? m.Groups[1].Value.Trim() : "(no name)")];

    private static List<Guid> Ids(string html) => [.. Rows(html).Select(r => Guid.Parse(IdPattern().Match(r).Groups[1].Value))];

    private static string LastVisit(string html, string name)
    {
        var row = Rows(html).Single(r => NamePattern().Match(r).Groups[1].Value.Trim() == name);
        var match = LastVisitPattern().Match(row);
        match.Success.ShouldBeTrue($"{name}'s row shows a last visit");
        return match.Groups[1].Value.Trim();
    }

    /// <summary>The pager's summary and where its "next" link leads.</summary>
    private static (string Summary, string Next) Pager(string html)
    {
        var summary = SummaryPattern().Match(html);
        var next = NextPattern().Match(html);
        summary.Success.ShouldBeTrue("the list has a pager");
        next.Success.ShouldBeTrue("the pager has a next link");
        return (summary.Groups[1].Value.Trim(), next.Groups[1].Value);
    }

    private static string Tile(string html, string key)
    {
        var tiles = TilePattern().Matches(html).Select(m => m.Value).Where(t => t.Contains($"data-key=\"{key}\"", StringComparison.Ordinal)).ToList();
        tiles.Count.ShouldBe(1, $"one order tile {key}");
        return tiles[0];
    }

    [GeneratedRegex("<li data-testid=\"client-row\"[^>]*>(.*?)</li>", RegexOptions.Singleline)]
    private static partial Regex RowPattern();

    [GeneratedRegex("data-testid=\"client-name\"[^>]*>([^<]*)<")]
    private static partial Regex NamePattern();

    [GeneratedRegex("href=\"/admin/clients/([0-9a-f-]{36})\"")]
    private static partial Regex IdPattern();

    [GeneratedRegex("data-testid=\"client-last-visit\"[^>]*>[^<:]*:\\s*([^<]*)<")]
    private static partial Regex LastVisitPattern();

    [GeneratedRegex("data-testid=\"pager-summary\">([^<]*)<")]
    private static partial Regex SummaryPattern();

    [GeneratedRegex("<a href=\"([^\"]*)\" rel=\"next\"")]
    private static partial Regex NextPattern();

    [GeneratedRegex("<a\\b[^>]*data-testid=\"filter-tile\"[^>]*>")]
    private static partial Regex TilePattern();

    /// <summary>The text of every statement the host sends while recording.</summary>
    private sealed class CommandRecorder : DbCommandInterceptor
    {
        private readonly ConcurrentQueue<string> _commands = new();

        public IReadOnlyList<string> Commands => [.. _commands];

        public void Clear() => _commands.Clear();

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            _commands.Enqueue(command.CommandText);
            return ValueTask.FromResult(result);
        }

        public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
        {
            _commands.Enqueue(command.CommandText);
            return ValueTask.FromResult(result);
        }
    }
}