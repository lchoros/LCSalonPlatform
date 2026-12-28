using System.Net;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using NodaTime.Text;
using Salon.Core.Appointments;
using Salon.Core.Catalog;
using Salon.Core.Clients;
using Salon.Core.Identity;
using Salon.Core.Settings;
using Salon.Core.Staff;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Services.Appointments;
using Salon.Services.Availability;
using Salon.Services.Settings;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Appointments;

/// <summary>
/// ADR 0171: how far ahead a salon lets its clients book is for booking online; the desk books and moves up to a year
/// ahead. The salon lets clients book thirty days ahead here, and the visits are for the last day of the year.
/// </summary>
[Collection(SharedDatabase.Name)]
public partial class DeskAYearAheadTests(SalonWebApplicationFactory factory) : IAsyncLifetime
{
    private const string Host = "ahead.localhost";
    private const string FormPath = "/admin/appointments/new";
    private const string CalendarPath = "/admin/appointments/calendar";
    private const int OnlineDays = 30;
    private static readonly DateTimeZone London = DateTimeZoneProviders.Tzdb["Europe/London"];

    private Tenant _tenant = null!;
    private Guid _clientId;
    private Guid _annaId;
    private Guid _tomId;
    private Guid _cutId;
    private Guid _colourId;
    private LocalDate _today;
    private LocalDate _lastDay;

    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        _tenant = await factory.CreateTenantAsync("ahead", name: "Ahead");
        await SeedAsync();
        await InTenantAsync(async s =>
        {
            await s.GetRequiredService<ISettingService>().SaveAsync(new BookingSettings { MaxAdvanceDays = OnlineDays });
            return true;
        });
        _today = SystemClock.Instance.GetCurrentInstant().InZone(London).Date;
        _lastDay = _today.PlusDays(365);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task The_desk_is_offered_times_up_to_a_year_ahead_and_a_client_online_up_to_the_salons_days()
    {
        (await TimesAsync(_lastDay, GapAudience.Desk)).ShouldContain(On(_lastDay, 10));
        (await TimesAsync(_lastDay.PlusDays(1), GapAudience.Desk)).ShouldBeEmpty();

        (await TimesAsync(_today.PlusDays(OnlineDays), GapAudience.Online)).ShouldContain(On(_today.PlusDays(OnlineDays), 10));
        (await TimesAsync(_today.PlusDays(OnlineDays + 1), GapAudience.Online)).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_visit_of_several_services_follows_the_same_rule()
    {
        VisitPart[] parts = [new(_cutId, _annaId), new(_colourId, null)];

        (await PlanAsync(parts, _lastDay, GapAudience.Desk)).ShouldContain(v => v.Start == On(_lastDay, 10));
        (await PlanAsync(parts, _lastDay.PlusDays(1), GapAudience.Desk)).ShouldBeEmpty();
        (await PlanAsync(parts, _today.PlusDays(OnlineDays + 1), GapAudience.Online)).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_crafted_online_booking_or_move_past_the_salons_days_is_refused()
    {
        var tooFar = On(_today.PlusDays(OnlineDays + 1), 10);
        await Should.ThrowAsync<SlotNoLongerAvailableException>(() => BookAsync(tooFar, AppointmentSource.Online));
        var visit = await BookAsync(On(_today.PlusDays(5), 10), AppointmentSource.Online);

        await Should.ThrowAsync<SlotNoLongerAvailableException>(() => InTenantAsync(s => s.GetRequiredService<IBookingService>()
            .MoveAsync(visit.Id, _annaId, tooFar, audience: GapAudience.Online)));

        (await StartAsync(visit.Id)).ShouldBe(On(_today.PlusDays(5), 10));
    }

    [Fact]
    public async Task The_booking_form_books_the_last_day_and_says_plainly_when_a_day_is_too_far()
    {
        using var client = await factory.SignedInClientAsync(Host, _tenant.Id, Role.Owner);
        var page = await GetAsync(client, FormAddress(_lastDay));
        page.ShouldContain($"max=\"{Iso(_lastDay)}\"");
        page.ShouldContain($"value=\"{InstantPattern.ExtendedIso.Format(On(_lastDay, 10))}\"");
        page.ShouldNotContain("data-testid=\"too-far\"");

        var booked = await PostBookingAsync(client, page, _lastDay);
        booked.StatusCode.ShouldBe(HttpStatusCode.Redirect, await booked.Content.ReadAsStringAsync());
        (await GetAsync(client, booked.Headers.Location!.OriginalString)).ShouldContain("Olivia");

        var after = _lastDay.PlusDays(1);
        var tooFar = await GetAsync(client, FormAddress(after));
        TooFar(tooFar).ShouldBe($"You can book up to a year ahead, until {Long(_lastDay)}. Choose an earlier day.");
        tooFar.ShouldNotContain("data-testid=\"no-slots\"", Case.Sensitive, "the diary is not full, the day is out of reach");

        var refused = await PostBookingAsync(client, page, after);
        Error(WebUtility.HtmlDecode(await refused.Content.ReadAsStringAsync())).ShouldBe($"You can book up to a year ahead, until {Long(_lastDay)}. Choose an earlier day.");
    }

    [Theory]
    [InlineData("9999-12-31")]
    [InlineData("9999-12-01")]
    public async Task A_day_at_the_end_of_time_is_only_too_far(string date)
    {
        using var client = await factory.SignedInClientAsync(Host, _tenant.Id, Role.Owner);

        (await GetAsync(client, $"{FormPath}?clientId={_clientId}&serviceId={_cutId}&date={date}")).ShouldContain("data-testid=\"too-far\"");
    }

    [Fact]
    public async Task The_next_free_day_is_looked_for_past_the_salons_online_days()
    {
        var far = _today.PlusDays(200);
        await AddTimeOffAsync(far, far.PlusDays(2));
        using var client = await factory.SignedInClientAsync(Host, _tenant.Id, Role.Owner);

        var page = await GetAsync(client, FormAddress(far));

        page.ShouldContain("data-testid=\"no-slots\"");
        page.ShouldMatch($"date={Iso(far.PlusDays(3))}[^\"]*\" data-testid=\"next-free\"");
    }

    [Fact]
    public async Task The_card_moves_a_visit_to_the_last_day_and_says_plainly_when_a_day_is_too_far()
    {
        var visit = await BookAsync(On(_today.PlusDays(3), 10), AppointmentSource.Admin);
        using var client = await factory.SignedInClientAsync(Host, _tenant.Id, Role.Owner);
        var after = _lastDay.PlusDays(1);

        var tooFar = await GetAsync(client, $"{CalendarPath}/{visit.Id}?staffId={_annaId}&date={Iso(after)}");
        tooFar.ShouldContain($"max=\"{Iso(_lastDay)}\"");
        tooFar.ShouldContain($"data-testid=\"move-no-slots\">You can book up to a year ahead, until {Long(_lastDay)}. Choose an earlier day.<");
        var refused = await PostMoveAsync(client, visit.Id, after);
        Error(WebUtility.HtmlDecode(await refused.Content.ReadAsStringAsync())).ShouldBe($"You can book up to a year ahead, until {Long(_lastDay)}. Choose an earlier day.");
        (await StartAsync(visit.Id)).ShouldBe(On(_today.PlusDays(3), 10));

        var page = await GetAsync(client, $"{CalendarPath}/{visit.Id}?staffId={_annaId}&date={Iso(_lastDay)}");
        page.ShouldContain($"start={Uri.EscapeDataString(InstantPattern.ExtendedIso.Format(On(_lastDay, 10)))}#move-confirm");
        (await PostMoveAsync(client, visit.Id, _lastDay)).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await StartAsync(visit.Id)).ShouldBe(On(_lastDay, 10));
    }

    [Fact]
    public async Task A_drop_is_taken_on_the_last_day_and_refused_in_plain_words_on_the_day_after()
    {
        var visit = await BookAsync(On(_today.PlusDays(3), 10), AppointmentSource.Admin);
        using var client = await factory.SignedInClientAsync(Host, _tenant.Id, Role.Owner);

        (await PostDropAsync(client, visit.Id, _tomId, _lastDay)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await StartAsync(visit.Id)).ShouldBe(On(_lastDay, 11));

        var refused = await PostDropAsync(client, visit.Id, _tomId, _lastDay.PlusDays(1));
        refused.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await refused.Content.ReadAsStringAsync()).ShouldBe($"You can book up to a year ahead, until {Long(_lastDay)}. Choose an earlier day.");
        (await StartAsync(visit.Id)).ShouldBe(On(_lastDay, 11));
    }

    [Fact]
    public async Task The_diary_its_stamp_the_rota_and_time_off_work_on_the_last_day()
    {
        using var client = await factory.SignedInClientAsync(Host, _tenant.Id, Role.Owner);
        foreach (var view in new[] { "day", "week" })
        {
            var address = $"view={view}&date={Iso(_lastDay)}&staff={_annaId}";
            (await GetAsync(client, $"{CalendarPath}?{address}")).ShouldNotContain("data-testid=\"calendar-block\"");
            var before = await GetAsync(client, $"{CalendarPath}/stamp?{address}");
            var visit = await BookAsync(On(_lastDay, 10), AppointmentSource.Admin);

            (await GetAsync(client, $"{CalendarPath}?{address}")).ShouldContain($"data-appointment-id=\"{visit.Id}\"");
            (await GetAsync(client, $"{CalendarPath}/stamp?{address}")).ShouldNotBe(before);
            await InTenantAsync(s => s.GetRequiredService<IBookingService>().CancelAsync(visit.Id, byClient: false, reason: null));
            (await GetAsync(client, $"{CalendarPath}/stamp?{address}")).ShouldBe(before);
        }

        // The rota is the same week after week: Tom starts at ten there too. Time off that day takes Anna's times.
        (await TimesAsync(_lastDay, GapAudience.Desk, _tomId))[0].ShouldBe(On(_lastDay, 10));
        await AddTimeOffAsync(_lastDay, _lastDay);
        (await TimesAsync(_lastDay, GapAudience.Desk)).ShouldBeEmpty();
        (await TimesAsync(_lastDay, GapAudience.Desk, _tomId)).ShouldNotBeEmpty();
    }

    [Fact]
    public async Task The_desk_cancels_a_visit_past_the_online_days_and_moves_one_nearer()
    {
        var kept = await BookAsync(On(_lastDay, 10), AppointmentSource.Admin);
        var cancelled = await BookAsync(On(_lastDay, 12), AppointmentSource.Admin);
        using var client = await factory.SignedInClientAsync(Host, _tenant.Id, Role.Owner);

        (await GetAsync(client, $"{CalendarPath}/{kept.Id}")).ShouldContain("data-testid=\"move-slot\"");
        (await PostMoveAsync(client, kept.Id, _today.PlusDays(8))).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await StartAsync(kept.Id)).ShouldBe(On(_today.PlusDays(8), 10));

        await InTenantAsync(s => s.GetRequiredService<IBookingService>().CancelAsync(cancelled.Id, byClient: false, reason: null));
        (await TimesAsync(_lastDay, GapAudience.Desk)).ShouldContain(On(_lastDay, 12));
    }

    private static string Iso(LocalDate day) => LocalDatePattern.Iso.Format(day);

    private static string Long(LocalDate day) => day.ToString("dddd d MMMM yyyy", System.Globalization.CultureInfo.GetCultureInfo("en-GB"));

    private static string TooFar(string html) => Text(html, "too-far");

    private static string Error(string html) => Text(html, "error");

    private static string Text(string html, string testId) => Regex.Match(html, $"data-testid=\"{testId}\"[^>]*>(?<text>[^<]*)<").Groups["text"].Value.Trim();

    private static Instant On(LocalDate day, int hour) => London.AtLeniently(day.At(new LocalTime(hour, 0))).ToInstant();

    private string FormAddress(LocalDate day) => $"{FormPath}?clientId={_clientId}&serviceId={_cutId}&staffId={_annaId}&date={Iso(day)}";

    private Task<List<Instant>> TimesAsync(LocalDate day, GapAudience audience, Guid? staffId = null)
        => InTenantAsync(async s => (await s.GetRequiredService<IAvailabilityService>().GetSlotsAsync(_cutId, staffId ?? _annaId, day, day, audience)).Select(t => t.Start).ToList());

    private Task<IReadOnlyList<VisitSlot>> PlanAsync(VisitPart[] parts, LocalDate day, GapAudience audience)
        => InTenantAsync(s => s.GetRequiredService<IAvailabilityService>().GetVisitPlanAsync(parts, day, day, audience));

    private Task<Appointment> BookAsync(Instant start, AppointmentSource source)
        => InTenantAsync(s => s.GetRequiredService<IBookingService>().BookAsync(new BookAppointmentRequest(_clientId, _annaId, _cutId, start, source)));

    private Task<Instant> StartAsync(Guid id)
        => InTenantAsync(s => s.GetRequiredService<SalonDbContext>().Appointments.AsNoTracking().Where(a => a.Id == id).Select(a => a.Start).SingleAsync());

    private Task<int> AddTimeOffAsync(LocalDate from, LocalDate to)
        => InTenantAsync(s =>
        {
            var db = s.GetRequiredService<SalonDbContext>();
            db.StaffTimeOff.Add(new StaffTimeOff { StaffMemberId = _annaId, FromDate = from, ToDate = to, CreatedAt = SystemClock.Instance.GetCurrentInstant() });
            return db.SaveChangesAsync();
        });

    private static async Task<string> GetAsync(HttpClient client, string path)
    {
        var response = await client.GetAsync(new Uri(path, UriKind.Relative));
        response.StatusCode.ShouldBe(HttpStatusCode.OK, path);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    private Task<HttpResponseMessage> PostBookingAsync(HttpClient client, string page, LocalDate day)
        => PostAsync(client, FormPath, page, new()
        {
            ["ClientId"] = _clientId.ToString(),
            ["ServiceId"] = _cutId.ToString(),
            ["StaffMemberId"] = _annaId.ToString(),
            ["Start"] = InstantPattern.ExtendedIso.Format(On(day, 10)),
            ["Date"] = Iso(day),
            ["AnyStaff"] = "false",
        });

    private async Task<HttpResponseMessage> PostMoveAsync(HttpClient client, Guid id, LocalDate day)
        => await PostAsync(client, $"{CalendarPath}/{id}/move", await GetAsync(client, $"{CalendarPath}/{id}"), new()
        {
            ["staffMemberId"] = _annaId.ToString(),
            ["start"] = InstantPattern.ExtendedIso.Format(On(day, 10)),
            ["date"] = Iso(day),
        });

    private static async Task<HttpResponseMessage> PostDropAsync(HttpClient client, Guid id, Guid staffId, LocalDate day)
        => await PostAsync(client, $"{CalendarPath}/{id}/drop", await GetAsync(client, $"{CalendarPath}/{id}"), new()
        {
            ["staffMemberId"] = staffId.ToString(),
            ["date"] = Iso(day),
            ["minute"] = "660",
        });

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string path, string pageWithToken, Dictionary<string, string> fields)
    {
        fields["__RequestVerificationToken"] = IdentityTestClient.AntiForgeryToken(pageWithToken);
        return await client.PostAsync(new Uri(path, UriKind.Relative), new FormUrlEncodedContent(fields));
    }

    private async Task<T> InTenantAsync<T>(Func<IServiceProvider, Task<T>> action)
    {
        await using var scope = factory.CreateTenantScope(_tenant.Id);
        return await action(scope.ServiceProvider);
    }

    private Task<bool> SeedAsync()
        => InTenantAsync(async s =>
        {
            var db = s.GetRequiredService<SalonDbContext>();
            var now = SystemClock.Instance.GetCurrentInstant();
            var anna = new StaffMember { DisplayName = "Anna", SortOrder = 1, CreatedAt = now };
            var tom = new StaffMember { DisplayName = "Tom", SortOrder = 2, CreatedAt = now };
            db.StaffMembers.AddRange(anna, tom);
            foreach (var day in WorkingHoursRules.Week)
            {
                db.WorkingHours.Add(new WorkingHours { StaffMemberId = anna.Id, Day = day, Start = new LocalTime(9, 0), End = new LocalTime(17, 0) });
                db.WorkingHours.Add(new WorkingHours { StaffMemberId = tom.Id, Day = day, Start = new LocalTime(10, 0), End = new LocalTime(14, 0) });
            }

            var cut = new Service { Name = "Cut", Duration = Duration.FromMinutes(30), Price = 20m, Currency = "GBP" };
            var colour = new Service { Name = "Colour", Duration = Duration.FromMinutes(60), Price = 60m, Currency = "GBP" };
            db.Services.AddRange(cut, colour);
            var client = new Client { FirstName = "Olivia", LastName = "Brown", CreatedAt = now, UpdatedAt = now };
            db.Clients.Add(client);
            await db.SaveChangesAsync();
            (_clientId, _annaId, _tomId, _cutId, _colourId) = (client.Id, anna.Id, tom.Id, cut.Id, colour.Id);
            return true;
        });
}