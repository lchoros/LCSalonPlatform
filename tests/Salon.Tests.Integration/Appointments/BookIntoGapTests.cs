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
/// From the diary's gap band to the desk's booking form (ADR 0146): the band names its visit, and the form says whose
/// processing time it is and when, marks the times that start inside it, and says so when nothing for the chosen
/// service fits. The visit is looked up in the salon's own data each time, so a moved, cancelled or foreign visit
/// shows no line, and so does "anyone", where each time goes to the least busy person. Anna works 09:00–17:00; "Colour" is 180 minutes with 60 minutes of processing after the first 60,
/// so a colour at 10:00 leaves her free 11:00–12:00. "Fringe" is 30 minutes and fits; "Long" is 90 and does not.
/// </summary>
[Collection(SharedDatabase.Name)]
public partial class BookIntoGapTests(SalonWebApplicationFactory factory) : IAsyncLifetime
{
    private const string FormPath = "/admin/appointments/new";
    private const string Host = "gap-desk.localhost";
    private static readonly DateTimeZone London = DateTimeZoneProviders.Tzdb["Europe/London"];

    private Tenant _tenant = null!;
    private Guid _annaId;
    private Guid _colourId;
    private Guid _fringeId;
    private Guid _longId;
    private Guid _oliviaId;
    private Guid _mayaId;
    private LocalDate _day;

    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        _tenant = await factory.CreateTenantAsync("gap-desk", name: "Gap Desk");
        _day = SystemClock.Instance.GetCurrentInstant().InZone(London).Date.PlusDays(1);
        (_annaId, _colourId, _fringeId, _longId, _oliviaId, _mayaId) = await SeedAsync(_tenant.Id);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task The_diary_s_gap_band_names_its_visit_so_the_form_knows_which_gap_it_came_from()
    {
        var colour = await BookAsync(_tenant.Id, _oliviaId, _colourId, At(10, 0));
        using var client = await factory.SignedInClientAsync(Host, _tenant.Id, Role.Owner);

        var html = await GetAsync(client, $"/admin/appointments/calendar?view=day&date={Iso(_day)}&staff={_annaId}");

        var band = GapBand().Match(html);
        band.Success.ShouldBeTrue();
        band.Groups["href"].Value.ShouldBe($"{FormPath}?date={Iso(_day)}&staffId={_annaId}&gap={colour.Id}");
    }

    [Fact]
    public async Task Coming_from_the_gap_the_form_says_whose_processing_time_it_is_before_a_service_is_chosen()
    {
        var colour = await BookAsync(_tenant.Id, _oliviaId, _colourId, At(10, 0));
        using var client = await factory.SignedInClientAsync(Host, _tenant.Id, Role.Owner);

        var html = await GetAsync(client, $"{FormPath}?date={Iso(_day)}&staffId={_annaId}&gap={colour.Id}");

        Hint(html).ShouldBe("Booking into Olivia's processing time with Anna, 11:00–12:00 (60 min). Times that start inside it are marked.");
        html.ShouldContain("data-testid=\"slots-hint\"", customMessage: "the usual hint to choose a service stays");
    }

    [Fact]
    public async Task The_times_that_start_inside_the_gap_are_marked_and_no_other()
    {
        var colour = await BookAsync(_tenant.Id, _oliviaId, _colourId, At(10, 0));
        using var client = await factory.SignedInClientAsync(Host, _tenant.Id, Role.Owner);

        var html = await GetAsync(client, $"{FormPath}?date={Iso(_day)}&staffId={_annaId}&serviceId={_fringeId}&gap={colour.Id}");

        var slots = Slots(html);
        slots.ShouldNotBeEmpty();
        var marked = slots.Where(s => s.InGap).Select(s => s.Start).ToList();
        marked.ShouldNotBeEmpty("a 30-minute fringe fits in an hour of processing");
        marked.First().ShouldBe(At(11, 0));
        marked.ShouldAllBe(start => start >= At(11, 0) && start < At(12, 0));
        slots.Where(s => !s.InGap).ShouldAllBe(s => s.Start < At(11, 0) || s.Start >= At(12, 0), "every time inside the gap is marked");
        slots.ShouldContain(s => !s.InGap, "the rest of the day is still offered");
        Hint(html).ShouldStartWith("Booking into Olivia's processing time with Anna, 11:00–12:00");
    }

    [Fact]
    public async Task When_nothing_for_the_chosen_service_fits_the_line_says_so()
    {
        var colour = await BookAsync(_tenant.Id, _oliviaId, _colourId, At(10, 0));
        using var client = await factory.SignedInClientAsync(Host, _tenant.Id, Role.Owner);

        var html = await GetAsync(client, $"{FormPath}?date={Iso(_day)}&staffId={_annaId}&serviceId={_longId}&gap={colour.Id}");

        Slots(html).ShouldNotContain(s => s.InGap);
        Hint(html).ShouldBe("Booking into Olivia's processing time with Anna, 11:00–12:00 (60 min). Nothing for this service fits inside it; a shorter one may.");
    }

    [Fact]
    public async Task The_gap_stays_with_the_form_through_the_client_search_the_choices_and_a_refused_time()
    {
        var colour = await BookAsync(_tenant.Id, _oliviaId, _colourId, At(10, 0));
        using var client = await factory.SignedInClientAsync(Host, _tenant.Id, Role.Owner);
        var html = await GetAsync(client, $"{FormPath}?date={Iso(_day)}&staffId={_annaId}&serviceId={_fringeId}&gap={colour.Id}&q=Maya");

        Count(html, $"name=\"gap\" value=\"{colour.Id}\"").ShouldBeGreaterThanOrEqualTo(2 + Slots(html).Count, "the search form, the choices form and every time carry it");
        html.ShouldContain($"clientId={_mayaId}&serviceId={_fringeId}&staffId={_annaId}&gap={colour.Id}", customMessage: "picking a client keeps it");

        // The time is taken between the page and the press: the page comes back with the message and the gap's line.
        var token = IdentityTestClient.AntiForgeryToken(html);
        await BookAsync(_tenant.Id, _oliviaId, _fringeId, At(11, 0));
        using var refused = await client.PostAsync(new Uri(FormPath, UriKind.Relative), new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["ClientId"] = _mayaId.ToString(),
            ["ServiceId"] = _fringeId.ToString(),
            ["StaffMemberId"] = _annaId.ToString(),
            ["Start"] = InstantPattern.ExtendedIso.Format(At(11, 0)),
            ["Date"] = Iso(_day),
            ["AnyStaff"] = "false",
            ["gap"] = colour.Id.ToString(),
            ["__RequestVerificationToken"] = token,
        }));

        refused.StatusCode.ShouldBe(HttpStatusCode.OK);
        var again = WebUtility.HtmlDecode(await refused.Content.ReadAsStringAsync());
        again.ShouldContain("data-testid=\"error\"");
        Hint(again).ShouldStartWith("Booking into Olivia's processing time with Anna, 11:00–12:00");
    }

    [Fact]
    public async Task Another_day_another_person_a_cancelled_visit_or_another_salon_s_visit_shows_no_line()
    {
        var colour = await BookAsync(_tenant.Id, _oliviaId, _colourId, At(10, 0));
        var other = await factory.CreateTenantAsync("gap-desk-other", name: "Other Desk");
        var (otherAnna, otherColour, _, _, otherClient, _) = await SeedAsync(other.Id);
        var foreign = await BookAsync(other.Id, otherClient, otherColour, At(10, 0), otherAnna);
        var maria = await AddPersonAsync("Maria");
        using var client = await factory.SignedInClientAsync(Host, _tenant.Id, Role.Owner);

        NoHint(await GetAsync(client, $"{FormPath}?date={Iso(_day.PlusDays(1))}&staffId={_annaId}&gap={colour.Id}"));
        NoHint(await GetAsync(client, $"{FormPath}?date={Iso(_day)}&staffId={maria}&gap={colour.Id}"));
        NoHint(await GetAsync(client, $"{FormPath}?date={Iso(_day)}&staffId={_annaId}&gap={foreign.Id}"));
        NoHint(await GetAsync(client, $"{FormPath}?date={Iso(_day)}&staffId={_annaId}&gap=not-a-visit"));

        await InTenantAsync(_tenant.Id, sp => sp.GetRequiredService<IBookingService>().CancelAsync(colour.Id, byClient: false, reason: null));
        NoHint(await GetAsync(client, $"{FormPath}?date={Iso(_day)}&staffId={_annaId}&gap={colour.Id}"));
    }

    [Fact]
    public async Task Under_anyone_there_is_no_line_because_each_time_goes_to_the_least_busy_person_not_to_the_gap()
    {
        var colour = await BookAsync(_tenant.Id, _oliviaId, _colourId, At(10, 0));
        var maria = await AddPersonAsync("Maria");
        using var client = await factory.SignedInClientAsync(Host, _tenant.Id, Role.Owner);

        var html = await GetAsync(client, $"{FormPath}?date={Iso(_day)}&serviceId={_fringeId}&gap={colour.Id}");

        Slots(html).ShouldContain(s => s.StaffId == maria && s.Start == At(11, 0), "under anyone the 11:00 goes to Maria, who has nothing booked");
        Slots(html).ShouldNotContain(s => s.InGap);
        NoHint(html);
        html.ShouldContain($"name=\"gap\" value=\"{colour.Id}\"", customMessage: "the gap still travels, so choosing Anna again brings the line back");
    }

    [Fact]
    public async Task The_polish_form_says_it_in_polish()
    {
        var polish = await factory.CreateTenantAsync("gap-desk-pl", "pl-PL", "PLN", "Salon PL");
        var (anna, colourService, _, _, ola, _) = await SeedAsync(polish.Id, "Ola");
        var start = DateTimeZoneProviders.Tzdb["Europe/Warsaw"].AtLeniently(_day.At(new LocalTime(10, 0))).ToInstant();
        var colour = await BookAsync(polish.Id, ola, colourService, start, anna);
        using var client = await factory.SignedInClientAsync("gap-desk-pl.localhost", polish.Id, Role.Owner);

        var html = await GetAsync(client, $"{FormPath}?date={Iso(_day)}&staffId={anna}&gap={colour.Id}");

        Hint(html).ShouldBe("Rezerwacja w przerwie wizyty (Ola, Anna): 11:00–12:00, 60 min. Godziny zaczynające się w przerwie są oznaczone.");
    }

    private static void NoHint(string html) => html.ShouldNotContain("data-testid=\"gap-hint\"");

    private static string Hint(string html)
    {
        var match = HintPattern().Match(html);
        match.Success.ShouldBeTrue("the form shows the gap's line");
        return Regex.Replace(match.Groups["text"].Value, @"\s+", " ").Trim();
    }

    private static List<(Instant Start, Guid StaffId, bool InGap)> Slots(string html)
        => SlotPattern().Matches(html)
            .Select(m => (InstantPattern.ExtendedIso.Parse(m.Groups["start"].Value).Value, Guid.Parse(m.Groups["staff"].Value), m.Groups["rest"].Value.Contains("data-testid=\"in-gap\"", StringComparison.Ordinal)))
            .ToList();

    private static int Count(string html, string needle) => html.Split(needle).Length - 1;

    private static string Iso(LocalDate day) => LocalDatePattern.Iso.Format(day);

    private Instant At(int hour, int minute) => London.AtLeniently(_day.At(new LocalTime(hour, minute))).ToInstant();

    private static async Task<string> GetAsync(HttpClient client, string path)
    {
        var response = await client.GetAsync(new Uri(path, UriKind.Relative));
        response.StatusCode.ShouldBe(HttpStatusCode.OK, path);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    private Task<Appointment> BookAsync(Guid tenantId, Guid clientId, Guid serviceId, Instant start, Guid? staffId = null)
        => InTenantAsync(tenantId, sp => sp.GetRequiredService<IBookingService>().BookAsync(
            new BookAppointmentRequest(clientId, staffId ?? _annaId, serviceId, start, AppointmentSource.Admin)));

    private async Task InTenantAsync(Guid tenantId, Func<IServiceProvider, Task> action)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        await action(scope.ServiceProvider);
    }

    private async Task<T> InTenantAsync<T>(Guid tenantId, Func<IServiceProvider, Task<T>> action)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        return await action(scope.ServiceProvider);
    }

    private async Task<Guid> AddPersonAsync(string name)
    {
        await using var scope = factory.CreateTenantScope(_tenant.Id);
        var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
        var person = new StaffMember { DisplayName = name, Colour = "#0F766E", SortOrder = 2, CreatedAt = SystemClock.Instance.GetCurrentInstant() };
        db.StaffMembers.Add(person);
        foreach (var day in WorkingHoursRules.Week)
        {
            db.WorkingHours.Add(new WorkingHours { StaffMemberId = person.Id, Day = day, Start = new LocalTime(9, 0), End = new LocalTime(17, 0) });
        }

        await db.SaveChangesAsync();
        return person.Id;
    }

    private async Task<(Guid Anna, Guid Colour, Guid Fringe, Guid Long, Guid Olivia, Guid Maya)> SeedAsync(Guid tenantId, string firstClient = "Olivia")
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

        var colour = new Service { Name = "Colour", Duration = Duration.FromMinutes(180), Price = 90m, Currency = "GBP", ProcessingMinutes = 60, ProcessingStartsAfterMinutes = 60 };
        var fringe = new Service { Name = "Fringe", Duration = Duration.FromMinutes(30), Price = 10m, Currency = "GBP" };
        var longOne = new Service { Name = "Long", Duration = Duration.FromMinutes(90), Price = 50m, Currency = "GBP" };
        db.Services.AddRange(colour, fringe, longOne);
        var olivia = new Client { FirstName = firstClient, LastName = "Brown", Phone = "+447700900123", CreatedAt = now, UpdatedAt = now };
        var maya = new Client { FirstName = "Maya", LastName = "Green", Phone = "+447700900124", CreatedAt = now, UpdatedAt = now };
        db.Clients.AddRange(olivia, maya);
        await db.SaveChangesAsync();
        return (anna.Id, colour.Id, fringe.Id, longOne.Id, olivia.Id, maya.Id);
    }

    [GeneratedRegex("<a href=\"(?<href>[^\"]+)\"\\s+data-testid=\"calendar-gap\"")]
    private static partial Regex GapBand();

    [GeneratedRegex("data-testid=\"gap-hint\"[^>]*>(?<text>.*?)</p>", RegexOptions.Singleline)]
    private static partial Regex HintPattern();

    [GeneratedRegex("name=\"StaffMemberId\" value=\"(?<staff>[^\"]+)\"\\s*/>\\s*<input type=\"hidden\" name=\"Start\" value=\"(?<start>[^\"]+)\"(?<rest>.*?)</li>", RegexOptions.Singleline)]
    private static partial Regex SlotPattern();
}