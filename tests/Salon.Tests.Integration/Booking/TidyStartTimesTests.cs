using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using NodaTime.Text;
using Salon.Api.Contracts.Booking;
using Salon.Core.Appointments;
using Salon.Core.Booking;
using Salon.Core.Catalog;
using Salon.Core.Clients;
using Salon.Core.Identity;
using Salon.Core.Settings;
using Salon.Core.Staff;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Services.Availability;
using Salon.Services.Settings;
using Salon.Tests.Integration.Infrastructure;
using ApiAvailabilityRequest = Salon.Api.Contracts.Booking.AvailabilityRequest;

namespace Salon.Tests.Integration.Booking;

/// <summary>
/// Start times that suit the diary (ADR 0111) over HTTP and through the availability service. Each salon has Anna and
/// Tom (every day 09:00–17:00) and two 30-minute services, Cut and Colour. Tomorrow Anna is busy 09:00–10:00 and
/// 12:00–12:20 (a visit the desk lengthened), Tom 09:00–10:50. With the setting on, a client is not offered 10:15
/// with Anna (a quarter of an hour left before it) and is offered 12:20 (flush, off the grid); with it off, nothing
/// changes; the desk is never restricted.
/// </summary>
[Collection(SharedDatabase.Name)]
public partial class TidyStartTimesTests(SalonWebApplicationFactory factory) : IAsyncLifetime
{
    private const string HostA = "studio-20.localhost";
    private const string HostB = "salon-pl.localhost";

    private static readonly DateTimeZone London = DateTimeZoneProviders.Tzdb["Europe/London"];
    private static readonly DateTimeZone Warsaw = DateTimeZoneProviders.Tzdb["Europe/Warsaw"];

    private Tenant _studio = null!;
    private Tenant _polish = null!;
    private SalonSetup _a = null!;
    private SalonSetup _b = null!;
    private LocalDate _day;

    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        factory.Sms.Clear();
        _studio = await factory.CreateTenantAsync("studio-20", name: "Studio 20");
        _polish = await factory.CreateTenantAsync("salon-pl", "pl-PL", "PLN", "Salon PL");
        _day = SystemClock.Instance.GetCurrentInstant().InZone(London).Date.PlusDays(1);
        _a = await SeedSalonAsync(_studio.Id, London, "GBP");
        _b = await SeedSalonAsync(_polish.Id, Warsaw, "PLN");
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task With_the_setting_off_the_time_page_and_every_rule_give_the_plain_grid()
    {
        using var client = factory.ClientFor(HostA);

        var page = await GetAsync(client, TimePath(_a, _a.AnnaId));

        var grid = await SlotsAsync(_studio.Id, s => s.GetSlotsAsync(_a.CutId, _a.AnnaId, _day, _day));
        Starts(page).ShouldBe(grid.Select(s => s.Start).ToList());
        Starts(page).ShouldContain(At(London, 10, 15), "the setting is off by default");
        Starts(page).ShouldNotContain(At(London, 12, 20));

        foreach (var rule in new[] { SlotRule.Client, SlotRule.Bookable })
        {
            foreach (Guid? staff in new Guid?[] { _a.AnnaId, null })
            {
                var plain = await SlotsAsync(_studio.Id, s => s.GetSlotsAsync(_a.CutId, staff, _day, _day, null));
                (await SlotsAsync(_studio.Id, s => s.GetSlotsAsync(_a.CutId, staff, _day, _day, null, rule))).ShouldBe(plain, $"{rule}, {staff}");
            }

            foreach (var parts in Visits(_a))
            {
                var plain = Flat(await SlotsAsync(_studio.Id, s => s.GetVisitPlanAsync(parts, _day, _day)));
                Flat(await SlotsAsync(_studio.Id, s => s.GetVisitPlanAsync(parts, _day, _day, rule))).ShouldBe(plain, $"{rule}, {parts.Count} parts");
            }
        }
    }

    [Fact]
    public async Task With_the_setting_on_the_time_page_hides_the_sliver_and_offers_the_flush_start_off_the_grid()
    {
        await TidyAsync(_studio.Id, on: true);
        using var client = factory.ClientFor(HostA);

        var anna = Starts(await GetAsync(client, TimePath(_a, _a.AnnaId)));
        var anyone = Starts(await GetAsync(client, TimePath(_a, null)));

        anna.ShouldContain(At(London, 10, 0), "flush after the first visit");
        anna.ShouldNotContain(At(London, 10, 15), "10:00–10:15 would be left");
        anna.ShouldContain(At(London, 10, 30));
        anna.ShouldContain(At(London, 12, 20), "flush after the lengthened visit, off the quarter hours");
        anna.ShouldNotContain(At(London, 12, 30));
        anna.ShouldNotContain(At(London, 12, 45));
        anna.ShouldContain(At(London, 13, 0));
        anna.ShouldNotContain(At(London, 16, 15), "16:45–17:00 would be left");
        anna.ShouldContain(At(London, 16, 30));
        anna.ShouldBeInOrder();
        anna.Distinct().Count().ShouldBe(anna.Count);

        anyone.ShouldNotContain(At(London, 10, 15), "a sliver for Anna, and Tom is busy");
        anyone.ShouldContain(At(London, 10, 50), "flush for Tom");
        anyone.ShouldContain(At(London, 12, 20));
        anyone.ShouldNotContain(At(London, 16, 15), "a sliver for both");

        // The app's time screen is the same page's query (ADR 0097): the same times.
        using var api = Api(HostA);
        var times = await AvailabilityAsync(api, new ApiAvailabilityRequest([new VisitPartRequest(_a.CutId, _a.AnnaId.ToString())], Date: Iso(_day)));
        times.Times.Select(t => t.LocalTime).ShouldContain("12:20");
        times.Times.Select(t => t.LocalTime).ShouldNotContain("10:15");
    }

    [Fact]
    public async Task A_flush_start_off_the_grid_books_through_the_public_flow()
    {
        await TidyAsync(_studio.Id, on: true);
        await SaveSettingsAsync(_studio.Id, s => s.RequireSmsVerification = false);
        using var client = factory.ClientFor(HostA);
        var start = At(London, 12, 20);
        var path = $"/book/{_a.CutId}/details?start={Uri.EscapeDataString(InstantPattern.ExtendedIso.Format(start))}&staff={_a.AnnaId}";
        var form = await GetAsync(client, path);

        var response = await client.PostAsync(new Uri($"/book/{_a.CutId}/details", UriKind.Relative), new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Start"] = InstantPattern.ExtendedIso.Format(start),
            ["StaffMemberId"] = _a.AnnaId.ToString(),
            ["FirstName"] = "Olivia",
            ["LastName"] = "Brown",
            ["Phone"] = "07700 900123",
            ["Email"] = "olivia@example.com",
            ["__RequestVerificationToken"] = IdentityTestClient.AntiForgeryToken(form),
        }));

        response.StatusCode.ShouldBe(HttpStatusCode.Redirect, await response.Content.ReadAsStringAsync());
        response.Headers.Location.ShouldNotBeNull().OriginalString.ShouldStartWith("/book/done/");
        var booked = (await AppointmentsAsync(_studio.Id)).Single(a => a.Source == AppointmentSource.Online);
        (booked.Start, booked.End, booked.StaffMemberId).ShouldBe((start, At(London, 12, 50), _a.AnnaId));
    }

    [Fact]
    public async Task The_client_s_change_page_follows_the_rule_and_moves_the_visit_to_a_flush_start()
    {
        await TidyAsync(_studio.Id, on: true);
        var token = await AddVisitAsync(_studio.Id, _a, _a.AnnaId, At(London, 15, 0), At(London, 15, 30), AppointmentSource.Online);
        using var client = factory.ClientFor(HostA);
        var changePath = $"/book/change/{token}";
        await ProveVisitAsync(client, token);

        var page = await GetAsync(client, $"{changePath}?date={Iso(_day)}");

        page.ShouldContain(ChangeButton(At(London, 12, 20)));
        page.ShouldNotContain(ChangeButton(At(London, 10, 15)));
        var moved = await client.PostAsync(new Uri(changePath, UriKind.Relative), new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Start"] = InstantPattern.ExtendedIso.Format(At(London, 12, 20)),
            ["StaffMemberId"] = _a.AnnaId.ToString(),
            ["__RequestVerificationToken"] = IdentityTestClient.AntiForgeryToken(page),
        }));

        moved.StatusCode.ShouldBe(HttpStatusCode.OK);
        WebUtility.HtmlDecode(await moved.Content.ReadAsStringAsync()).ShouldContain("Your appointment has been moved.");
        (await AppointmentsAsync(_studio.Id)).Single(a => a.Source == AppointmentSource.Online).Start.ShouldBe(At(London, 12, 20));
    }

    [Fact]
    public async Task The_back_office_booking_form_is_not_restricted()
    {
        await TidyAsync(_studio.Id, on: true);
        using var client = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);

        var form = await GetAsync(client, $"/admin/appointments/new?clientId={_a.ClientId}&serviceId={_a.CutId}&staffId={_a.AnnaId}&date={Iso(_day)}");

        var offered = DeskStarts(form);
        offered.ShouldBe((await SlotsAsync(_studio.Id, s => s.GetSlotsAsync(_a.CutId, _a.AnnaId, _day, _day))).Select(s => s.Start).ToList());
        offered.ShouldContain(At(London, 10, 15), "the desk may leave a gap on purpose");
        offered.ShouldNotContain(At(London, 12, 20), "the desk keeps the plain grid");
    }

    [Fact]
    public async Task Another_salon_s_setting_does_not_change_this_salon_s_times()
    {
        await TidyAsync(_polish.Id, on: true);
        using var studio = factory.ClientFor(HostA);
        using var polish = factory.ClientFor(HostB);

        var studioTimes = Starts(await GetAsync(studio, TimePath(_a, _a.AnnaId)));
        var polishTimes = Starts(await GetAsync(polish, TimePath(_b, _b.AnnaId)));

        studioTimes.ShouldContain(At(London, 10, 15));
        studioTimes.ShouldNotContain(At(London, 12, 20));
        polishTimes.ShouldNotContain(At(Warsaw, 10, 15));
        polishTimes.ShouldContain(At(Warsaw, 12, 20));
    }

    [Fact]
    public async Task A_visit_of_several_services_is_one_stretch_per_person()
    {
        await TidyAsync(_studio.Id, on: true);

        // One person for both parts: one hour with Anna, judged as a whole.
        var alone = (await SlotsAsync(_studio.Id, s => s.GetVisitPlanAsync([new VisitPart(_a.CutId, _a.AnnaId), new VisitPart(_a.ColourId, _a.AnnaId)], _day, _day, SlotRule.Client))).Select(s => s.Start).ToList();
        alone.ShouldContain(At(London, 10, 0));
        alone.ShouldNotContain(At(London, 10, 15));
        alone.ShouldNotContain(At(London, 10, 45), "it would end at 11:45, a quarter of an hour before her noon visit");
        alone.ShouldContain(At(London, 11, 0));
        alone.ShouldContain(At(London, 12, 20));

        // Anna's cut, then Tom's colour: each person's own day counts. Tom is free from 10:50.
        List<VisitPart> split = [new VisitPart(_a.CutId, _a.AnnaId), new VisitPart(_a.ColourId, _a.TomId)];
        var plain = await SlotsAsync(_studio.Id, s => s.GetVisitPlanAsync(split, _day, _day));
        var tidy = await SlotsAsync(_studio.Id, s => s.GetVisitPlanAsync(split, _day, _day, SlotRule.Client));
        plain[0].Start.ShouldBe(At(London, 10, 30), "the grid: Tom from 11:00, ten minutes after his visit");
        tidy[0].Start.ShouldBe(At(London, 11, 0), "10:30 and 10:45 leave Tom ten and twenty-five minutes");
        tidy[0].StaffMemberIds.ShouldBe([_a.AnnaId, _a.TomId]);
        tidy.Select(s => s.Start).ShouldNotContain(At(London, 10, 45));
    }

    private string TimePath(SalonSetup salon, Guid? staffId)
        => $"/book/{salon.CutId}?date={Iso(_day)}&staff={(staffId is { } id ? id.ToString() : "any")}";

    private static List<IReadOnlyList<VisitPart>> Visits(SalonSetup salon) =>
    [
        [new VisitPart(salon.CutId, null)],
        [new VisitPart(salon.CutId, salon.AnnaId)],
        [new VisitPart(salon.CutId, salon.AnnaId), new VisitPart(salon.ColourId, salon.AnnaId)],
        [new VisitPart(salon.CutId, salon.AnnaId), new VisitPart(salon.ColourId, salon.TomId)],
        [new VisitPart(salon.CutId, null), new VisitPart(salon.ColourId, null)],
    ];

    private static List<string> Flat(IEnumerable<VisitSlot> plan) => [.. plan.Select(s => $"{s.Start} {s.End} {string.Join(",", s.StaffMemberIds)}")];

    private Instant At(DateTimeZone zone, int hour, int minute) => zone.AtStrictly(_day.At(new LocalTime(hour, minute))).ToInstant();

    private static string Iso(LocalDate date) => LocalDatePattern.Iso.Format(date);

    private static string ChangeButton(Instant start) => $"name=\"Start\" value=\"{InstantPattern.ExtendedIso.Format(start)}\"";

    /// <summary>The starts the public time page links to, in the order shown.</summary>
    private static List<Instant> Starts(string html)
        => [.. SlotLinkPattern().Matches(html).Select(m => InstantPattern.ExtendedIso.Parse(Uri.UnescapeDataString(m.Groups["start"].Value)).Value)];

    /// <summary>The starts the desk's booking form offers.</summary>
    private static List<Instant> DeskStarts(string html)
        => [.. DeskStartPattern().Matches(html).Select(m => InstantPattern.ExtendedIso.Parse(m.Groups["start"].Value).Value)];

    private static async Task<string> GetAsync(HttpClient client, string path)
    {
        var response = await client.GetAsync(new Uri(path, UriKind.Relative));
        response.StatusCode.ShouldBe(HttpStatusCode.OK, path);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    private HttpClient Api(string host)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri($"https://{host}"), HandleCookies = false });
        client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        return client;
    }

    private static async Task<Availability> AvailabilityAsync(HttpClient client, ApiAvailabilityRequest request)
    {
        var response = await client.PostAsJsonAsync(new Uri(BookingApi.Availability, UriKind.Relative), request);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<Availability>())!;
    }

    private async Task<T> SlotsAsync<T>(Guid tenantId, Func<IAvailabilityService, Task<T>> ask)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        return await ask(scope.ServiceProvider.GetRequiredService<IAvailabilityService>());
    }

    private Task TidyAsync(Guid tenantId, bool on) => SaveSettingsAsync(tenantId, s => s.TidyStartTimes = on);

    private async Task SaveSettingsAsync(Guid tenantId, Action<BookingSettings> change)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        var settings = scope.ServiceProvider.GetRequiredService<ISettingService>();
        var current = await settings.LoadAsync<BookingSettings>();
        change(current);
        await settings.SaveAsync(current);
    }

    /// <summary>Signs Olivia in as the visit's client by the code texted to her (ADR 0154).</summary>
    private async Task ProveVisitAsync(HttpClient client, string token)
    {
        var ask = await GetAsync(client, $"/book/mine/{token}");
        var sent = await client.PostAsync(new Uri($"/book/mine/{token}", UriKind.Relative), new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = IdentityTestClient.AntiForgeryToken(ask),
        }));
        var codePath = sent.Headers.Location.ShouldNotBeNull().OriginalString;
        var proved = await client.PostAsync(new Uri(codePath.Split('?')[0], UriKind.Relative), new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Code"] = factory.Sms.LastCodeFor("+447700900999").ShouldNotBeNull(),
            ["__RequestVerificationToken"] = IdentityTestClient.AntiForgeryToken(await GetAsync(client, codePath)),
        }));
        proved.StatusCode.ShouldBe(HttpStatusCode.Redirect);
    }

    private async Task<List<Appointment>> AppointmentsAsync(Guid tenantId)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        return await scope.ServiceProvider.GetRequiredService<SalonDbContext>().Appointments.AsNoTracking().OrderBy(a => a.Start).ToListAsync();
    }

    /// <summary>A booked visit written straight to the tables, with the client's own link; returns the link's token.</summary>
    private async Task<string> AddVisitAsync(Guid tenantId, SalonSetup salon, Guid staffId, Instant start, Instant end, AppointmentSource source)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
        var appointment = new Appointment
        {
            TenantId = tenantId,
            ClientId = salon.ClientId,
            StaffMemberId = staffId,
            ServiceId = salon.CutId,
            Start = start,
            End = end,
            Status = AppointmentStatus.Booked,
            Source = source,
            PriceAmount = 20m,
            Currency = salon.Currency,
            DurationMinutes = (int)(end - start).TotalMinutes,
            CreatedAt = SystemClock.Instance.GetCurrentInstant(),
            PublicToken = PublicBookingToken.Generate(),
        };
        db.Appointments.Add(appointment);
        db.AppointmentStatusChanges.Add(new AppointmentStatusChange { TenantId = tenantId, AppointmentId = appointment.Id, To = AppointmentStatus.Booked, At = appointment.CreatedAt });
        await db.SaveChangesAsync();
        return appointment.PublicToken!;
    }

    private async Task<SalonSetup> SeedSalonAsync(Guid tenantId, DateTimeZone zone, string currency)
    {
        SalonSetup salon;
        await using (var scope = factory.CreateTenantScope(tenantId))
        {
            var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
            var now = SystemClock.Instance.GetCurrentInstant();
            var anna = new StaffMember { DisplayName = "Anna", SortOrder = 1, CreatedAt = now };
            var tom = new StaffMember { DisplayName = "Tom", SortOrder = 2, CreatedAt = now };
            db.StaffMembers.AddRange(anna, tom);
            foreach (var day in WorkingHoursRules.Week)
            {
                db.WorkingHours.Add(new WorkingHours { StaffMemberId = anna.Id, Day = day, Start = new LocalTime(9, 0), End = new LocalTime(17, 0) });
                db.WorkingHours.Add(new WorkingHours { StaffMemberId = tom.Id, Day = day, Start = new LocalTime(9, 0), End = new LocalTime(17, 0) });
            }

            var cut = new Service { Name = "Cut", Duration = Duration.FromMinutes(30), Price = 20m, Currency = currency, SortOrder = 1 };
            var colour = new Service { Name = "Colour", Duration = Duration.FromMinutes(30), Price = 40m, Currency = currency, SortOrder = 2 };
            db.Services.AddRange(cut, colour);
            var client = new Client { FirstName = "Olivia", LastName = "Brown", Phone = "+447700900999", CreatedAt = now, UpdatedAt = now };
            db.Clients.Add(client);
            await db.SaveChangesAsync();
            salon = new SalonSetup(anna.Id, tom.Id, cut.Id, colour.Id, client.Id, currency);
        }

        Instant At(int hour, int minute) => zone.AtStrictly(_day.At(new LocalTime(hour, minute))).ToInstant();
        await AddVisitAsync(tenantId, salon, salon.AnnaId, At(9, 0), At(10, 0), AppointmentSource.Admin);
        await AddVisitAsync(tenantId, salon, salon.AnnaId, At(12, 0), At(12, 20), AppointmentSource.Admin);
        await AddVisitAsync(tenantId, salon, salon.TomId, At(9, 0), At(10, 50), AppointmentSource.Admin);
        return salon;
    }

    [GeneratedRegex("href=\"/book/[^\"]*[?&]start=(?<start>[^&\"]+)[^\"]*\" data-testid=\"slot\"")]
    private static partial Regex SlotLinkPattern();

    [GeneratedRegex("name=\"Start\"[^>]*value=\"(?<start>[^\"]+)\"")]
    private static partial Regex DeskStartPattern();

    private sealed record SalonSetup(Guid AnnaId, Guid TomId, Guid CutId, Guid ColourId, Guid ClientId, string Currency);
}