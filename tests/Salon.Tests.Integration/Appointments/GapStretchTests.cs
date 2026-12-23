using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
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
/// ADR 0135 step 5: the desk stretches or shortens the processing gap of one visit from its card, because the colour
/// needs longer to develop, or less. The gap starts where it did; the second part and the visit's end move later or
/// earlier with it, checked like a move: nothing the person is busy with may be in the way, and the visit stays inside
/// their hours. The card's history says it happened. Anna works 09:00–17:00; "Colour" is 180 minutes with 60 minutes
/// of processing after the first 60 (10:00 gives 10:00–11:00, gap 11:00–12:00, 12:00–13:00); "Cut" is 30 minutes.
/// </summary>
[Collection(SharedDatabase.Name)]
public class GapStretchTests(SalonWebApplicationFactory factory) : IAsyncLifetime
{
    private const string CalendarPath = "/admin/appointments/calendar";
    private const string Host = "gap-stretch.localhost";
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
        _tenant = await factory.CreateTenantAsync("gap-stretch", name: "Gap Stretch");
        await SeedAsync();
        _day = SystemClock.Instance.GetCurrentInstant().InZone(London).Date.PlusDays(1);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Stretching_the_gap_moves_the_second_part_and_the_end_later()
    {
        var colour = await BookAsync(_oliviaId, _colourId, At(10, 0));

        await ChangeGapAsync(colour.Id, 75);

        var row = await RowAsync(colour.Id);
        (row.Start, row.GapStart, row.GapEnd, row.End).ShouldBe((At(10, 0), (Instant?)At(11, 0), (Instant?)At(12, 15), At(13, 15)));
        row.DurationMinutes.ShouldBe(195, "the visit is longer by what the gap grew");
        row.PriceAmount.ShouldBe(90m, "the price stays as booked");
    }

    [Fact]
    public async Task Shortening_the_gap_moves_the_second_part_and_the_end_earlier()
    {
        var colour = await BookAsync(_oliviaId, _colourId, At(10, 0));

        await ChangeGapAsync(colour.Id, 45);

        var row = await RowAsync(colour.Id);
        (row.GapEnd, row.End, row.DurationMinutes).ShouldBe(((Instant?)At(11, 45), At(12, 45), 165));
    }

    [Fact]
    public async Task A_stretch_into_another_visit_is_refused_and_changes_nothing()
    {
        var colour = await BookAsync(_oliviaId, _colourId, At(10, 0));
        await BookAsync(_mayaId, _cutId, At(13, 0));

        await Should.ThrowAsync<SlotNoLongerAvailableException>(() => ChangeGapAsync(colour.Id, 75));

        var row = await RowAsync(colour.Id);
        (row.GapEnd, row.End).ShouldBe(((Instant?)At(12, 0), At(13, 0)));
    }

    [Fact]
    public async Task Shortening_the_gap_onto_a_visit_booked_into_it_is_refused()
    {
        var colour = await BookAsync(_oliviaId, _colourId, At(10, 0));
        await BookAsync(_mayaId, _cutId, At(11, 15));

        // The second part would start at 11:30, while Maya's cut runs to 11:45.
        await Should.ThrowAsync<SlotNoLongerAvailableException>(() => ChangeGapAsync(colour.Id, 30));

        var shorterStillFits = await ChangeGapAsync(colour.Id, 45);
        shorterStillFits.GapEnd.ShouldBe(At(11, 45));
    }

    [Fact]
    public async Task A_stretch_past_the_person_s_hours_is_refused()
    {
        var colour = await BookAsync(_oliviaId, _colourId, At(14, 0));

        await Should.ThrowAsync<SlotNoLongerAvailableException>(() => ChangeGapAsync(colour.Id, 75));
    }

    [Fact]
    public async Task A_visit_without_a_gap_or_a_length_out_of_range_is_refused()
    {
        var cut = await BookAsync(_mayaId, _cutId, At(9, 0));
        var colour = await BookAsync(_oliviaId, _colourId, At(10, 0));

        await Should.ThrowAsync<InvalidOperationException>(() => ChangeGapAsync(cut.Id, 30));
        await Should.ThrowAsync<ArgumentOutOfRangeException>(() => ChangeGapAsync(colour.Id, 7));
        await Should.ThrowAsync<ArgumentOutOfRangeException>(() => ChangeGapAsync(colour.Id, 0));
    }

    [Fact]
    public async Task A_cancelled_visit_keeps_its_gap()
    {
        var colour = await BookAsync(_oliviaId, _colourId, At(10, 0));
        await InTenantAsync(sp => sp.GetRequiredService<IBookingService>().CancelAsync(colour.Id, byClient: false, reason: null));

        await Should.ThrowAsync<AppointmentNotActiveException>(() => ChangeGapAsync(colour.Id, 75));
    }

    [Fact]
    public async Task A_visit_moved_after_a_stretch_keeps_its_new_length()
    {
        var colour = await BookAsync(_oliviaId, _colourId, At(10, 0));
        await ChangeGapAsync(colour.Id, 75);

        var moved = await InTenantAsync(sp => sp.GetRequiredService<IBookingService>().MoveAsync(colour.Id, _annaId, At(13, 0), audience: Salon.Services.Availability.GapAudience.Desk));

        (moved.GapStart, moved.GapEnd, moved.End).ShouldBe(((Instant?)At(14, 0), (Instant?)At(15, 15), At(16, 15)));
    }

    [Fact]
    public async Task A_stretched_visit_cannot_be_moved_where_its_extra_minutes_do_not_fit()
    {
        var colour = await BookAsync(_oliviaId, _colourId, At(10, 0));
        await ChangeGapAsync(colour.Id, 75);

        // The service's three hours would end at 17:00, inside Anna's day; this visit's three hours and a quarter do not.
        await Should.ThrowAsync<SlotNoLongerAvailableException>(() => InTenantAsync(sp => sp.GetRequiredService<IBookingService>()
            .MoveAsync(colour.Id, _annaId, At(14, 0), audience: Salon.Services.Availability.GapAudience.Desk)));

        (await RowAsync(colour.Id)).Start.ShouldBe(At(10, 0));
    }

    [Fact]
    public async Task The_card_offers_the_change_and_says_what_happened()
    {
        var colour = await BookAsync(_oliviaId, _colourId, At(10, 0));
        using var client = await factory.SignedInClientAsync(Host, _tenant.Id, Role.Owner);
        var cardPath = $"{CalendarPath}/{colour.Id}";

        var card = await GetAsync(client, cardPath);
        card.ShouldContain("data-testid=\"gap-form\"");
        card.ShouldContain("<option value=\"60\" selected=\"selected\">60 min</option>");

        var response = await client.PostAsync(new Uri($"{CalendarPath}/{colour.Id}/gap", UriKind.Relative), new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["minutes"] = "75",
            ["__RequestVerificationToken"] = IdentityTestClient.AntiForgeryToken(card),
        }));

        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        var calendar = await GetAsync(client, response.Headers.Location!.OriginalString);
        calendar.ShouldContain("Processing for Olivia Brown is now 75 minutes. The visit ends at 13:15.");
        var after = await GetAsync(client, cardPath);
        after.ShouldContain("11:00–12:15");
        after.ShouldContain("Processing time changed");
    }

    [Fact]
    public async Task The_card_says_why_a_stretch_was_refused()
    {
        var colour = await BookAsync(_oliviaId, _colourId, At(10, 0));
        await BookAsync(_mayaId, _cutId, At(13, 0));
        using var client = await factory.SignedInClientAsync(Host, _tenant.Id, Role.Owner);
        var cardPath = $"{CalendarPath}/{colour.Id}";
        var card = await GetAsync(client, cardPath);

        var response = await client.PostAsync(new Uri($"{CalendarPath}/{colour.Id}/gap", UriKind.Relative), new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["minutes"] = "90",
            ["__RequestVerificationToken"] = IdentityTestClient.AntiForgeryToken(card),
        }));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
        html.ShouldContain("data-testid=\"error\"");
        html.ShouldContain("Anna is not free for that long");
        (await RowAsync(colour.Id)).End.ShouldBe(At(13, 0));
    }

    [Fact]
    public async Task A_visit_without_a_gap_or_no_longer_active_shows_no_change()
    {
        var cut = await BookAsync(_mayaId, _cutId, At(9, 0));
        var colour = await BookAsync(_oliviaId, _colourId, At(10, 0));
        await InTenantAsync(sp => sp.GetRequiredService<IBookingService>().CancelAsync(colour.Id, byClient: false, reason: null));
        using var client = await factory.SignedInClientAsync(Host, _tenant.Id, Role.Owner);

        (await GetAsync(client, $"{CalendarPath}/{cut.Id}")).ShouldNotContain("data-testid=\"gap-form\"");
        (await GetAsync(client, $"{CalendarPath}/{colour.Id}")).ShouldNotContain("data-testid=\"gap-form\"");
    }

    private Task<Appointment> ChangeGapAsync(Guid appointmentId, int minutes)
        => InTenantAsync(sp => sp.GetRequiredService<IBookingService>().ChangeGapAsync(appointmentId, minutes));

    private Task<Appointment> RowAsync(Guid id)
        => InTenantAsync(sp => sp.GetRequiredService<SalonDbContext>().Appointments.AsNoTracking().SingleAsync(a => a.Id == id));

    private static async Task<string> GetAsync(HttpClient client, string path)
    {
        var response = await client.GetAsync(new Uri(path, UriKind.Relative));
        response.StatusCode.ShouldBe(HttpStatusCode.OK, path);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    private Instant At(int hour, int minute) => London.AtLeniently(_day.At(new LocalTime(hour, minute))).ToInstant();

    private Task<Appointment> BookAsync(Guid clientId, Guid serviceId, Instant start)
        => InTenantAsync(sp => sp.GetRequiredService<IBookingService>().BookAsync(
            new BookAppointmentRequest(clientId, _annaId, serviceId, start, AppointmentSource.Admin)));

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
        db.StaffMembers.Add(anna);
        foreach (var day in WorkingHoursRules.Week)
        {
            db.WorkingHours.Add(new WorkingHours { StaffMemberId = anna.Id, Day = day, Start = new LocalTime(9, 0), End = new LocalTime(17, 0) });
        }

        var colour = new Service { Name = "Colour", Duration = Duration.FromMinutes(180), Price = 90m, Currency = "GBP", ProcessingMinutes = 60, ProcessingStartsAfterMinutes = 60 };
        var cut = new Service { Name = "Cut", Duration = Duration.FromMinutes(30), Price = 20m, Currency = "GBP" };
        db.Services.AddRange(colour, cut);
        var olivia = new Client { FirstName = "Olivia", LastName = "Brown", Phone = "+447700900123", CreatedAt = now, UpdatedAt = now };
        var maya = new Client { FirstName = "Maya", LastName = "Green", Phone = "+447700900124", CreatedAt = now, UpdatedAt = now };
        db.Clients.AddRange(olivia, maya);
        await db.SaveChangesAsync();
        (_annaId, _colourId, _cutId, _oliviaId, _mayaId) = (anna.Id, colour.Id, cut.Id, olivia.Id, maya.Id);
    }
}