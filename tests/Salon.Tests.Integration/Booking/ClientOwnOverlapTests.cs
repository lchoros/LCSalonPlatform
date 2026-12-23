using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using NodaTime.Text;
using Salon.Core.Appointments;
using Salon.Core.Catalog;
using Salon.Core.Identity;
using Salon.Core.Settings;
using Salon.Core.Staff;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Services.Appointments;
using Salon.Services.Booking;
using Salon.Services.Clients;
using Salon.Services.Settings;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Booking;

/// <summary>
/// ADR 0135 step 6, the client's own overlap: the client is in the salon for the whole visit, so online they cannot
/// book themselves a second visit over one they already have. At the desk it is booked, because a nail service while
/// the colour develops is normal salon work, and the desk is told. The salon has Anna and Bella (every day
/// 09:00–17:00), a 3-hour colour and a 45-minute nail service, and Olivia, whose number the public form uses; bookings
/// are for tomorrow so the notice rules never interfere.
/// </summary>
[Collection(SharedDatabase.Name)]
public class ClientOwnOverlapTests(SalonWebApplicationFactory factory) : IAsyncLifetime
{
    private const string Host = "own-visit.localhost";
    private const string Phone = "07700 900123";
    private static readonly DateTimeZone London = DateTimeZoneProviders.Tzdb["Europe/London"];
    private static readonly Guid UserId = Guid.Parse("0190a1b2-c3d4-7e5f-8a9b-0c1d2e3f4a6f");

    private Tenant _tenant = null!;
    private Guid _oliviaId;
    private Guid _mayaId;
    private Guid _annaId;
    private Guid _bellaId;
    private Guid _colourId;
    private Guid _nailsId;
    private LocalDate _day;

    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        factory.Sms.Clear();
        _tenant = await factory.CreateTenantAsync("own-visit");
        await SeedSalonAsync();
        _day = SystemClock.Instance.GetCurrentInstant().InZone(London).Date.PlusDays(1);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Online_a_client_cannot_book_a_second_visit_over_their_own()
    {
        await BookAsync(_oliviaId, _annaId, _colourId, At(10, 0), AppointmentSource.Admin);

        await Should.ThrowAsync<ClientAlreadyBookedException>(
            () => BookAsync(_oliviaId, _bellaId, _nailsId, At(11, 0), AppointmentSource.Online));

        (await AppointmentsAsync()).Count.ShouldBe(1, "nothing was booked");
    }

    [Fact]
    public async Task The_refusal_is_a_kind_of_slot_taken_so_every_older_catch_still_holds()
    {
        // Every page and the app already turn SlotNoLongerAvailableException into "pick another time"; a new kind of
        // refusal that slipped past them would be an error page.
        typeof(SlotNoLongerAvailableException).IsAssignableFrom(typeof(ClientAlreadyBookedException)).ShouldBeTrue();
        await Task.CompletedTask;
    }

    [Fact]
    public async Task A_visit_that_only_touches_the_other_one_is_fine()
    {
        await BookAsync(_oliviaId, _annaId, _colourId, At(10, 0), AppointmentSource.Admin);

        var after = await BookAsync(_oliviaId, _bellaId, _nailsId, At(13, 0), AppointmentSource.Online);
        var before = await BookAsync(_oliviaId, _bellaId, _nailsId, At(9, 15), AppointmentSource.Online);

        after.Start.ShouldBe(At(13, 0));
        before.End.ShouldBe(At(10, 0));
    }

    [Fact]
    public async Task A_cancelled_visit_does_not_hold_the_client()
    {
        var colour = await BookAsync(_oliviaId, _annaId, _colourId, At(10, 0), AppointmentSource.Admin);
        await InTenantAsync(sp => sp.GetRequiredService<IBookingService>().CancelAsync(colour.Id, byClient: true, reason: null));

        var nails = await BookAsync(_oliviaId, _bellaId, _nailsId, At(11, 0), AppointmentSource.Online);

        nails.Start.ShouldBe(At(11, 0));
    }

    [Fact]
    public async Task Another_client_may_book_that_time()
    {
        await BookAsync(_oliviaId, _annaId, _colourId, At(10, 0), AppointmentSource.Admin);

        var maya = await BookAsync(_mayaId, _bellaId, _nailsId, At(11, 0), AppointmentSource.Online);

        maya.Start.ShouldBe(At(11, 0));
    }

    [Fact]
    public async Task The_desk_books_it_and_the_day_list_warns()
    {
        await BookAsync(_oliviaId, _annaId, _colourId, At(10, 0), AppointmentSource.Admin);
        using var client = await factory.SignedInClientAsync(Host, _tenant.Id, Role.Owner);

        var response = await PostDeskAsync(client, _bellaId, _nailsId, At(11, 0));

        response.StatusCode.ShouldBe(HttpStatusCode.Redirect, await response.Content.ReadAsStringAsync());
        (await AppointmentsAsync()).Count.ShouldBe(2, "the desk is warned, not refused");
        var day = await GetAsync(client, response.Headers.Location!.OriginalString);
        day.ShouldContain("data-testid=\"flash\"");
        day.ShouldContain("data-testid=\"notice\"");
        day.ShouldContain("Olivia Brown is also booked for Colour with Anna at 10:00 at this time.");
    }

    [Fact]
    public async Task A_visit_the_desk_moves_onto_another_of_the_client_s_visits_is_moved_and_the_calendar_warns()
    {
        await BookAsync(_oliviaId, _annaId, _colourId, At(10, 0), AppointmentSource.Admin);
        var nails = await BookAsync(_oliviaId, _bellaId, _nailsId, At(14, 0), AppointmentSource.Admin);
        using var client = await factory.SignedInClientAsync(Host, _tenant.Id, Role.Owner);
        var card = await GetAsync(client, $"/admin/appointments/calendar/{nails.Id}");

        var response = await client.PostAsync(new Uri($"/admin/appointments/calendar/{nails.Id}/move", UriKind.Relative), new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["staffMemberId"] = _bellaId.ToString(),
            ["start"] = InstantPattern.ExtendedIso.Format(At(11, 0)),
            ["date"] = LocalDatePattern.Iso.Format(_day),
            ["__RequestVerificationToken"] = IdentityTestClient.AntiForgeryToken(card),
        }));

        response.StatusCode.ShouldBe(HttpStatusCode.Redirect, await response.Content.ReadAsStringAsync());
        (await AppointmentsAsync()).Single(a => a.Id == nails.Id).Start.ShouldBe(At(11, 0), "the desk is warned, not refused");
        var calendar = await GetAsync(client, response.Headers.Location!.OriginalString);
        calendar.ShouldContain("data-testid=\"notice\"");
        calendar.ShouldContain("Olivia Brown is also booked for Colour with Anna at 10:00 at this time.");
    }

    [Fact]
    public async Task The_desk_is_not_warned_when_there_is_nothing_to_say()
    {
        await BookAsync(_oliviaId, _annaId, _colourId, At(10, 0), AppointmentSource.Admin);
        using var client = await factory.SignedInClientAsync(Host, _tenant.Id, Role.Owner);

        var response = await PostDeskAsync(client, _bellaId, _nailsId, At(13, 0));

        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        var day = await GetAsync(client, response.Headers.Location!.OriginalString);
        day.ShouldContain("data-testid=\"flash\"");
        day.ShouldNotContain("data-testid=\"notice\"");
    }

    [Fact]
    public async Task The_client_s_page_says_they_already_have_a_visit_then()
    {
        await BookAsync(_oliviaId, _annaId, _colourId, At(10, 0), AppointmentSource.Admin);
        await SaveSettingsAsync(s => s.RequireSmsVerification = false);
        using var client = factory.ClientFor(Host);

        var response = await PostDetailsAsync(client, At(11, 0));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
        html.ShouldContain("data-testid=\"slot-taken\"");
        html.ShouldContain("You already have a visit booked at this time.");
        html.ShouldNotContain("that time has just been taken");
        (await AppointmentsAsync()).Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_visit_booked_while_the_code_was_on_its_way_is_named_on_the_code_page()
    {
        using var client = factory.ClientFor(Host);
        var details = await PostDetailsAsync(client, At(11, 0));
        details.StatusCode.ShouldBe(HttpStatusCode.Redirect, await details.Content.ReadAsStringAsync());
        var verifyPath = details.Headers.Location!.OriginalString;
        // Meanwhile the client rang the salon and the desk booked her colour over the same time.
        await BookAsync(_oliviaId, _annaId, _colourId, At(10, 0), AppointmentSource.Admin);

        var page = await GetAsync(client, verifyPath);
        var posted = await client.PostAsync(new Uri(verifyPath, UriKind.Relative), new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Code"] = factory.Sms.LastCodeFor("+447700900123")!,
            ["__RequestVerificationToken"] = IdentityTestClient.AntiForgeryToken(page),
        }));

        posted.StatusCode.ShouldBe(HttpStatusCode.OK);
        WebUtility.HtmlDecode(await posted.Content.ReadAsStringAsync()).ShouldContain("You already have a visit booked at this time.");
        (await AppointmentsAsync()).Count.ShouldBe(1);
    }

    [Fact]
    public async Task The_change_link_cannot_move_a_visit_onto_another_of_the_client_s_visits()
    {
        await BookAsync(_oliviaId, _annaId, _colourId, At(10, 0), AppointmentSource.Admin);
        var nails = await BookAsync(_oliviaId, _bellaId, _nailsId, At(14, 0), AppointmentSource.Online);

        var onto = await RescheduleAsync(nails.PublicToken, _bellaId, At(11, 0));
        var clear = await RescheduleAsync(nails.PublicToken, _bellaId, At(13, 0));

        onto.Outcome.ShouldBe(PublicRescheduleOutcome.AlreadyBooked);
        clear.Outcome.ShouldBe(PublicRescheduleOutcome.Moved);
        (await AppointmentsAsync()).Single(a => a.Id == nails.Id).Start.ShouldBe(At(13, 0));
    }

    [Fact]
    public async Task A_visit_moved_a_little_does_not_overlap_itself()
    {
        var nails = await BookAsync(_oliviaId, _bellaId, _nailsId, At(14, 0), AppointmentSource.Online);

        var moved = await RescheduleAsync(nails.PublicToken, _bellaId, At(14, 15));

        moved.Outcome.ShouldBe(PublicRescheduleOutcome.Moved);
    }

    [Fact]
    public async Task The_parts_of_one_visit_do_not_count_against_each_other()
    {
        // Colour then nails as one online visit (ADR 0095/0096): back to back, one after the other, never an overlap.
        var visit = await InTenantAsync(sp => sp.GetRequiredService<IBookingService>().BookVisitAsync(
            new BookVisitRequest(_oliviaId, _annaId, [_colourId, _nailsId], At(10, 0), AppointmentSource.Online) { StaffMemberIds = [_annaId, _bellaId] }));

        visit.Count.ShouldBe(2);
    }

    private Task<Appointment> BookAsync(Guid clientId, Guid staffId, Guid serviceId, Instant start, AppointmentSource source)
        => InTenantAsync(sp => sp.GetRequiredService<IBookingService>().BookAsync(
            new BookAppointmentRequest(clientId, staffId, serviceId, start, source, null, source == AppointmentSource.Admin ? UserId : null)));

    private Task<PublicReschedule> RescheduleAsync(string? token, Guid? staffMemberId, Instant newStart)
        => InTenantAsync(sp => sp.GetRequiredService<IPublicBookingService>().RescheduleByTokenAsync(token, staffMemberId, newStart));

    private async Task<HttpResponseMessage> PostDeskAsync(HttpClient client, Guid staffId, Guid serviceId, Instant start)
    {
        const string formPath = "/admin/appointments/new";
        var page = await GetAsync(client, formPath);
        return await client.PostAsync(new Uri(formPath, UriKind.Relative), new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["ClientId"] = _oliviaId.ToString(),
            ["ServiceId"] = serviceId.ToString(),
            ["StaffMemberId"] = staffId.ToString(),
            ["Start"] = InstantPattern.ExtendedIso.Format(start),
            ["Date"] = LocalDatePattern.Iso.Format(_day),
            ["AnyStaff"] = "false",
            ["__RequestVerificationToken"] = IdentityTestClient.AntiForgeryToken(page),
        }));
    }

    /// <summary>The public details form for the nail service with Bella, posted with Olivia's number.</summary>
    private async Task<HttpResponseMessage> PostDetailsAsync(HttpClient client, Instant start)
    {
        var iso = InstantPattern.ExtendedIso.Format(start);
        var page = await GetAsync(client, $"/book/{_nailsId}/details?start={Uri.EscapeDataString(iso)}&staff={_bellaId}");
        return await client.PostAsync(new Uri($"/book/{_nailsId}/details", UriKind.Relative), new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Start"] = iso,
            ["StaffMemberId"] = _bellaId.ToString(),
            ["FirstName"] = "Olivia",
            ["LastName"] = "Brown",
            ["Phone"] = Phone,
            ["__RequestVerificationToken"] = IdentityTestClient.AntiForgeryToken(page),
        }));
    }

    private static async Task<string> GetAsync(HttpClient client, string path)
    {
        var response = await client.GetAsync(new Uri(path, UriKind.Relative));
        response.StatusCode.ShouldBe(HttpStatusCode.OK, path);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    private Task<List<Appointment>> AppointmentsAsync()
        => InTenantAsync(sp => sp.GetRequiredService<SalonDbContext>().Appointments.AsNoTracking().ToListAsync());

    private async Task SaveSettingsAsync(Action<BookingSettings> change)
    {
        await using var scope = factory.CreateTenantScope(_tenant.Id);
        var settings = scope.ServiceProvider.GetRequiredService<ISettingService>();
        var current = await settings.LoadAsync<BookingSettings>();
        change(current);
        await settings.SaveAsync(current);
    }

    private async Task<T> InTenantAsync<T>(Func<IServiceProvider, Task<T>> action)
    {
        await using var scope = factory.CreateTenantScope(_tenant.Id);
        return await action(scope.ServiceProvider);
    }

    private async Task SeedSalonAsync()
    {
        await using var scope = factory.CreateTenantScope(_tenant.Id);
        var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
        var now = SystemClock.Instance.GetCurrentInstant();
        var anna = new StaffMember { DisplayName = "Anna", SortOrder = 1, CreatedAt = now };
        var bella = new StaffMember { DisplayName = "Bella", SortOrder = 2, CreatedAt = now };
        db.StaffMembers.AddRange(anna, bella);
        foreach (var day in WorkingHoursRules.Week)
        {
            db.WorkingHours.Add(new WorkingHours { StaffMemberId = anna.Id, Day = day, Start = new LocalTime(9, 0), End = new LocalTime(17, 0) });
            db.WorkingHours.Add(new WorkingHours { StaffMemberId = bella.Id, Day = day, Start = new LocalTime(9, 0), End = new LocalTime(17, 0) });
        }

        var colour = new Service { Name = "Colour", Duration = Duration.FromMinutes(180), Price = 90m, Currency = "GBP", SortOrder = 1 };
        var nails = new Service { Name = "Nails", Duration = Duration.FromMinutes(45), Price = 25m, Currency = "GBP", SortOrder = 2 };
        db.Services.AddRange(colour, nails);
        await db.SaveChangesAsync();
        (_annaId, _bellaId, _colourId, _nailsId) = (anna.Id, bella.Id, colour.Id, nails.Id);

        var clients = scope.ServiceProvider.GetRequiredService<IClientService>();
        _oliviaId = await clients.CreateAsync(new CreateClientRequest("Olivia", "Brown", Phone));
        _mayaId = await clients.CreateAsync(new CreateClientRequest("Maya", "Green", "07700 900456"));
    }

    private Instant At(int hour, int minute) => London.AtLeniently(_day.At(new LocalTime(hour, minute))).ToInstant();
}