using System.Net;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using NodaTime.Text;
using Salon.Core.Appointments;
using Salon.Core.Catalog;
using Salon.Core.Clients;
using Salon.Core.Identity;
using Salon.Core.Staff;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Services.Appointments;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Appointments;

/// <summary>
/// The diary keeps itself current (ADR 0147): the page carries a stamp of what it shows and the address to ask for it
/// again; the stamp changes when something the page draws changes (a visit booked or cancelled on a shown day, for a
/// shown person) and not otherwise, so an open diary reloads only when there is something new to see. Anna and Maria
/// work 09:00–17:00; the diary is Anna's day.
/// </summary>
[Collection(SharedDatabase.Name)]
public partial class DiaryStaysCurrentTests(SalonWebApplicationFactory factory) : IAsyncLifetime
{
    private const string CalendarPath = "/admin/appointments/calendar";
    private const string Host = "live-diary.localhost";
    private static readonly DateTimeZone London = DateTimeZoneProviders.Tzdb["Europe/London"];

    private Tenant _tenant = null!;
    private Guid _annaId;
    private Guid _mariaId;
    private Guid _cutId;
    private Guid _oliviaId;
    private LocalDate _day;

    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        _tenant = await factory.CreateTenantAsync("live-diary", name: "Live Diary");
        _day = SystemClock.Instance.GetCurrentInstant().InZone(London).Date.PlusDays(1);
        await SeedAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task The_diary_carries_its_stamp_and_the_address_that_gives_it_again()
    {
        await BookAsync(_annaId, At(_day, 10, 0));
        using var client = await factory.SignedInClientAsync(Host, _tenant.Id, Role.Owner);

        var (stamp, path) = await PageStampAsync(client, DayPath());

        stamp.ShouldNotBeNullOrWhiteSpace();
        path.ShouldBe($"{CalendarPath}/stamp?view=day&date={Iso(_day)}&staff={_annaId}");
        using var answer = await client.GetAsync(new Uri(path, UriKind.Relative));
        answer.StatusCode.ShouldBe(HttpStatusCode.OK);
        answer.Content.Headers.ContentType!.MediaType.ShouldBe("text/plain");
        answer.Headers.CacheControl!.NoStore.ShouldBeTrue("a stale stamp would hide a new booking");
        (await answer.Content.ReadAsStringAsync()).ShouldBe(stamp);
        (await StampAsync(client, path)).ShouldBe(stamp, "nothing changed, nothing to reload");

        var (_, weekPath) = await PageStampAsync(client, $"{CalendarPath}?view=week&date={Iso(_day)}&staff={_annaId}");
        weekPath.ShouldStartWith($"{CalendarPath}/stamp?view=week&");
    }

    [Fact]
    public async Task Only_a_change_the_page_draws_changes_the_stamp()
    {
        using var client = await factory.SignedInClientAsync(Host, _tenant.Id, Role.Owner);
        var (before, path) = await PageStampAsync(client, DayPath());

        await BookAsync(_mariaId, At(_day, 10, 0));
        (await StampAsync(client, path)).ShouldBe(before, "Maria's visit is not on Anna's day");
        await BookAsync(_annaId, At(_day.PlusDays(1), 10, 0));
        (await StampAsync(client, path)).ShouldBe(before, "the next day is not shown");

        var visit = await BookAsync(_annaId, At(_day, 10, 0));
        var booked = await StampAsync(client, path);
        booked.ShouldNotBe(before, "a new visit on the shown day");
        (await PageStampAsync(client, DayPath())).Stamp.ShouldBe(booked, "the reloaded page carries the stamp it was told about");

        await InTenantAsync(sp => sp.GetRequiredService<IBookingService>().CancelAsync(visit.Id, byClient: false, reason: null));
        (await StampAsync(client, path)).ShouldNotBe(booked, "a cancelled visit leaves the diary");
    }

    [Fact]
    public async Task Signed_out_the_stamp_is_not_given()
    {
        using var signedIn = await factory.SignedInClientAsync(Host, _tenant.Id, Role.Owner);
        var (_, path) = await PageStampAsync(signedIn, DayPath());
        using var anonymous = factory.CreateClient(new() { BaseAddress = new Uri($"https://{Host}"), AllowAutoRedirect = false, HandleCookies = false });

        using var answer = await anonymous.GetAsync(new Uri(path, UriKind.Relative));

        answer.StatusCode.ShouldNotBe(HttpStatusCode.OK);
    }

    private string DayPath() => $"{CalendarPath}?view=day&date={Iso(_day)}&staff={_annaId}";

    private static string Iso(LocalDate day) => LocalDatePattern.Iso.Format(day);

    private static Instant At(LocalDate day, int hour, int minute) => London.AtLeniently(day.At(new LocalTime(hour, minute))).ToInstant();

    private static async Task<(string Stamp, string Path)> PageStampAsync(HttpClient client, string page)
    {
        var response = await client.GetAsync(new Uri(page, UriKind.Relative));
        response.StatusCode.ShouldBe(HttpStatusCode.OK, page);
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
        var match = StampPattern().Match(html);
        match.Success.ShouldBeTrue("the diary's grid carries its stamp and where to ask for it");
        return (match.Groups["stamp"].Value, match.Groups["path"].Value);
    }

    private static async Task<string> StampAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(new Uri(path, UriKind.Relative));
        response.StatusCode.ShouldBe(HttpStatusCode.OK, path);
        return await response.Content.ReadAsStringAsync();
    }

    private Task<Appointment> BookAsync(Guid staffId, Instant start)
        => InTenantAsync(sp => sp.GetRequiredService<IBookingService>().BookAsync(
            new BookAppointmentRequest(_oliviaId, staffId, _cutId, start, AppointmentSource.Admin)));

    private async Task<T> InTenantAsync<T>(Func<IServiceProvider, Task<T>> action)
    {
        await using var scope = factory.CreateTenantScope(_tenant.Id);
        return await action(scope.ServiceProvider);
    }

    private async Task SeedAsync()
    {
        await using var scope = factory.CreateTenantScope(_tenant.Id);
        var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
        var now = SystemClock.Instance.GetCurrentInstant();
        var anna = new StaffMember { DisplayName = "Anna", Colour = "#BE185D", SortOrder = 1, CreatedAt = now };
        var maria = new StaffMember { DisplayName = "Maria", Colour = "#0F766E", SortOrder = 2, CreatedAt = now };
        db.StaffMembers.AddRange(anna, maria);
        foreach (var person in new[] { anna, maria })
        {
            foreach (var day in WorkingHoursRules.Week)
            {
                db.WorkingHours.Add(new WorkingHours { StaffMemberId = person.Id, Day = day, Start = new LocalTime(9, 0), End = new LocalTime(17, 0) });
            }
        }

        var cut = new Service { Name = "Cut", Duration = Duration.FromMinutes(60), Price = 30m, Currency = "GBP" };
        db.Services.Add(cut);
        var olivia = new Client { FirstName = "Olivia", LastName = "Brown", Phone = "+447700900123", CreatedAt = now, UpdatedAt = now };
        db.Clients.Add(olivia);
        await db.SaveChangesAsync();
        (_annaId, _mariaId, _cutId, _oliviaId) = (anna.Id, maria.Id, cut.Id, olivia.Id);
    }

    [GeneratedRegex("data-testid=\"calendar-grid\"[^>]*?data-stamp=\"(?<stamp>[^\"]+)\"[^>]*?data-stamp-path=\"(?<path>[^\"]+)\"")]
    private static partial Regex StampPattern();
}