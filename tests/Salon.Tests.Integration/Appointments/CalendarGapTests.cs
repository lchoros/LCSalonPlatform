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
/// The diary shows a visit's processing gap (ADR 0135 step 4): a visit with a gap is drawn as its active parts, "1/2"
/// and "2/2", with a band between them that is free time and leads to the desk's booking form for that person and day;
/// a visit the desk booked into the gap takes the whole width of the column instead of a side lane; every piece of the
/// visit names the visit's own first row and length so a drag of either part moves the whole visit; the phone list and
/// the visit card show the visit once with its processing time. Anna works 09:00–17:00; "Colour" is 180 minutes with
/// 60 minutes of processing after the first 60; "Cut" is 60 minutes with no gap.
/// </summary>
[Collection(SharedDatabase.Name)]
public partial class CalendarGapTests(SalonWebApplicationFactory factory) : IAsyncLifetime
{
    private const string CalendarPath = "/admin/appointments/calendar";
    private const string Host = "gap-diary.localhost";
    private static readonly DateTimeZone London = DateTimeZoneProviders.Tzdb["Europe/London"];

    private Tenant _tenant = null!;
    private Guid _annaId;
    private Guid _colourId;
    private Guid _cutId;
    private Guid _oliviaId;
    private Guid _mayaId;
    private LocalDate _day;

    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        _tenant = await factory.CreateTenantAsync("gap-diary", name: "Gap Diary");
        await SeedAsync();
        _day = SystemClock.Instance.GetCurrentInstant().InZone(London).Date.PlusDays(1);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task A_visit_with_a_gap_is_drawn_as_two_parts_with_the_gap_between_and_a_visit_in_the_gap_takes_the_whole_width()
    {
        var colour = await BookAsync(_oliviaId, _colourId, At(10, 0));
        var cut = await BookAsync(_mayaId, _cutId, At(11, 0));
        colour.GapStart.ShouldBe(At(11, 0), "the visit kept the service's gap (step 2)");
        using var client = await factory.SignedInClientAsync(Host, _tenant.Id, Role.Owner);

        var html = await GetAsync(client, DayPath(_annaId));

        var blocks = Blocks(html);
        blocks.Select(b => (b.Id, b.Part)).ShouldBe([(colour.Id, "1"), (cut.Id, "0"), (colour.Id, "2")], "start order: the first part, the cut in the gap, the second part");
        blocks.ShouldAllBe(b => b.Style.Contains("margin-left: 0%; width: 100%"), "nothing overlaps once only the active parts are laid out");
        html.ShouldContain(">1/2<");
        html.ShouldContain(">2/2<");

        var first = blocks[0];
        var second = blocks[2];
        second.VisitRow.ShouldBe(first.VisitRow, "both parts name the visit's first row, so dragging either moves the visit");
        second.VisitSpan.ShouldBe(first.VisitSpan);
        first.VisitSpan.ShouldBe("12", "three hours in quarter-hour rows");
        blocks[1].VisitRow.ShouldBeNull("a visit without a gap is one piece and needs no visit row");

        var gap = GapBand().Match(html);
        gap.Success.ShouldBeTrue("the gap is drawn as a band of its own");
        Guid.Parse(gap.Groups["id"].Value).ShouldBe(colour.Id);
        gap.Groups["href"].Value.ShouldBe($"/admin/appointments/new?date={Iso(_day)}&staffId={_annaId}&gap={colour.Id}", "the free time leads to the desk's booking form for that person, day and gap (ADR 0146)");
        html.ShouldContain("Processing 11:00–12:00");
    }

    [Fact]
    public async Task The_phone_list_and_the_visit_card_show_the_visit_once_with_its_processing_time()
    {
        var colour = await BookAsync(_oliviaId, _colourId, At(10, 0));
        await BookAsync(_mayaId, _cutId, At(11, 0));
        using var client = await factory.SignedInClientAsync(Host, _tenant.Id, Role.Owner);

        var all = await GetAsync(client, $"{CalendarPath}?view=day&date={Iso(_day)}");
        Count(all, "data-testid=\"calendar-list-item\"").ShouldBe(2, "the colour is one visit in the list, not two parts");
        all.ShouldContain("10:00–13:00");
        all.ShouldContain("data-testid=\"calendar-list-gap\"");

        var card = await GetAsync(client, $"{CalendarPath}/{colour.Id}");
        card.ShouldContain("data-testid=\"card-gap\"");
        card.ShouldContain("11:00–12:00");
        card.ShouldContain("Anna is free for another client in this time.");
    }

    [Fact]
    public async Task A_visit_without_a_gap_is_drawn_as_before()
    {
        var cut = await BookAsync(_oliviaId, _cutId, At(10, 0));
        using var client = await factory.SignedInClientAsync(Host, _tenant.Id, Role.Owner);

        var html = await GetAsync(client, DayPath(_annaId));

        Blocks(html).ShouldHaveSingleItem().Part.ShouldBe("0");
        html.ShouldNotContain("data-testid=\"calendar-gap\"");
        html.ShouldNotContain(">1/2<");
        (await GetAsync(client, $"{CalendarPath}/{cut.Id}")).ShouldNotContain("data-testid=\"card-gap\"");
    }

    [Fact]
    public async Task The_polish_diary_names_the_parts_and_the_gap_in_polish()
    {
        var polish = await factory.CreateTenantAsync("gap-diary-pl", "pl-PL", "PLN", "Salon PL");
        var (annaId, colourId, clientId) = await SeedPolishAsync(polish.Id);
        await InTenantAsync(polish.Id, sp => sp.GetRequiredService<IBookingService>().BookAsync(
            new BookAppointmentRequest(clientId, annaId, colourId, DateTimeZoneProviders.Tzdb["Europe/Warsaw"].AtLeniently(_day.At(new LocalTime(10, 0))).ToInstant(), AppointmentSource.Admin)));
        using var client = await factory.SignedInClientAsync("gap-diary-pl.localhost", polish.Id, Role.Owner);

        var html = await GetAsync(client, $"{CalendarPath}?view=day&date={Iso(_day)}&staff={annaId}");

        html.ShouldContain("Przerwa 11:00–12:00");
        html.ShouldNotContain("Processing");
    }

    private static string Iso(LocalDate day) => LocalDatePattern.Iso.Format(day);

    private string DayPath(Guid staff) => $"{CalendarPath}?view=day&date={Iso(_day)}&staff={staff}";

    private static int Count(string html, string needle) => html.Split(needle).Length - 1;

    private static List<(Guid Id, string Part, string? VisitRow, string? VisitSpan, string Style)> Blocks(string html)
        => BlockPattern().Matches(html)
            .Select(m => (
                Guid.Parse(m.Groups["id"].Value),
                m.Groups["part"].Value,
                m.Groups["vrow"].Value.Length > 0 ? m.Groups["vrow"].Value : null,
                m.Groups["vspan"].Value.Length > 0 ? m.Groups["vspan"].Value : null,
                m.Groups["style"].Value))
            .ToList();

    private static async Task<string> GetAsync(HttpClient client, string path)
    {
        var response = await client.GetAsync(new Uri(path, UriKind.Relative));
        response.StatusCode.ShouldBe(HttpStatusCode.OK, path);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    private Instant At(int hour, int minute) => London.AtLeniently(_day.At(new LocalTime(hour, minute))).ToInstant();

    private Task<Appointment> BookAsync(Guid clientId, Guid serviceId, Instant start)
        => InTenantAsync(_tenant.Id, sp => sp.GetRequiredService<IBookingService>().BookAsync(
            new BookAppointmentRequest(clientId, _annaId, serviceId, start, AppointmentSource.Admin)));

    private async Task<T> InTenantAsync<T>(Guid tenantId, Func<IServiceProvider, Task<T>> action)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        return await action(scope.ServiceProvider);
    }

    private async Task SeedAsync()
    {
        await using var scope = factory.CreateTenantScope(_tenant.Id);
        var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
        var now = SystemClock.Instance.GetCurrentInstant();
        var anna = new StaffMember { DisplayName = "Anna", Colour = "#BE185D", SortOrder = 1, CreatedAt = now };
        db.StaffMembers.Add(anna);
        foreach (var day in WorkingHoursRules.Week)
        {
            db.WorkingHours.Add(new WorkingHours { StaffMemberId = anna.Id, Day = day, Start = new LocalTime(9, 0), End = new LocalTime(17, 0) });
        }

        var colour = new Service { Name = "Colour", Duration = Duration.FromMinutes(180), Price = 90m, Currency = "GBP", ProcessingMinutes = 60, ProcessingStartsAfterMinutes = 60 };
        var cut = new Service { Name = "Cut", Duration = Duration.FromMinutes(60), Price = 30m, Currency = "GBP" };
        db.Services.AddRange(colour, cut);
        var olivia = new Client { FirstName = "Olivia", LastName = "Brown", Phone = "+447700900123", CreatedAt = now, UpdatedAt = now };
        var maya = new Client { FirstName = "Maya", LastName = "Green", Phone = "+447700900124", CreatedAt = now, UpdatedAt = now };
        db.Clients.AddRange(olivia, maya);
        await db.SaveChangesAsync();
        (_annaId, _colourId, _cutId, _oliviaId, _mayaId) = (anna.Id, colour.Id, cut.Id, olivia.Id, maya.Id);
    }

    private async Task<(Guid AnnaId, Guid ColourId, Guid ClientId)> SeedPolishAsync(Guid tenantId)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
        var now = SystemClock.Instance.GetCurrentInstant();
        var anna = new StaffMember { DisplayName = "Anna", Colour = "#BE185D", SortOrder = 1, CreatedAt = now };
        db.StaffMembers.Add(anna);
        foreach (var day in WorkingHoursRules.Week)
        {
            db.WorkingHours.Add(new WorkingHours { StaffMemberId = anna.Id, Day = day, Start = new LocalTime(9, 0), End = new LocalTime(17, 0) });
        }

        var colour = new Service { Name = "Koloryzacja", Duration = Duration.FromMinutes(180), Price = 300m, Currency = "PLN", ProcessingMinutes = 60, ProcessingStartsAfterMinutes = 60 };
        db.Services.Add(colour);
        var ola = new Client { FirstName = "Ola", LastName = "Nowak", Phone = "+48600100200", CreatedAt = now, UpdatedAt = now };
        db.Clients.Add(ola);
        await db.SaveChangesAsync();
        return (anna.Id, colour.Id, ola.Id);
    }

    [GeneratedRegex("data-testid=\"calendar-block\"\\s+data-appointment-id=\"(?<id>[^\"]+)\"\\s+data-staff-id=\"[^\"]+\"\\s+data-status=\"[^\"]+\"\\s+data-part=\"(?<part>\\d)\"\\s+data-visit-row=\"(?<vrow>\\d*)\"\\s+data-visit-span=\"(?<vspan>\\d*)\"\\s+class=\"[^\"]*\"\\s+style=\"(?<style>[^\"]*)\"")]
    private static partial Regex BlockPattern();

    [GeneratedRegex("<a href=\"(?<href>[^\"]+)\"\\s+data-testid=\"calendar-gap\"\\s+data-appointment-id=\"(?<id>[^\"]+)\"")]
    private static partial Regex GapBand();
}