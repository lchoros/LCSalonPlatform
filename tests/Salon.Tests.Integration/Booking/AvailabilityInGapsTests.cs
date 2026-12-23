using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using NodaTime.Text;
using Salon.Core.Appointments;
using Salon.Core.Catalog;
using Salon.Core.Clients;
using Salon.Core.Settings;
using Salon.Core.Staff;
using Salon.Core.Tenancy;
using Salon.Services.Appointments;
using Salon.Services.Availability;
using Salon.Services.Booking;
using Salon.Services.Settings;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Booking;

/// <summary>
/// ADR 0135 step 3 over HTTP and through the availability service: the time a client waits inside a visit is the time
/// the staff member is free for somebody else, so a short service may be offered inside another visit's processing gap.
/// Each salon has Anna (every day 09:00–17:00), a 3-hour colour whose gap is the hour from 30 minutes in, and a
/// 30-minute cut; bookings are for tomorrow so the notice rules never interfere. The salon's own switch decides for the
/// client's pages and is off by default; the desk and the diary are never held by it.
/// </summary>
[Collection(SharedDatabase.Name)]
public partial class AvailabilityInGapsTests(SalonWebApplicationFactory factory) : IAsyncLifetime
{
    private const string Host = "gap-b.localhost";
    private static readonly DateTimeZone London = DateTimeZoneProviders.Tzdb["Europe/London"];
    private static readonly Guid UserId = Guid.Parse("0190a1b2-c3d4-7e5f-8a9b-0c1d2e3f4a5e");

    private Tenant _tenant = null!;
    private Guid _clientId;
    private Guid _colourClientId;
    private Guid _annaId;
    private Guid _colourId;
    private Guid _cutId;
    private LocalDate _day;

    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        _tenant = await factory.CreateTenantAsync("gap-b");
        (_clientId, _colourClientId, _annaId, _colourId, _cutId) = await SeedSalonAsync(_tenant.Id);
        _day = SystemClock.Instance.GetCurrentInstant().InZone(London).Date.PlusDays(1);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task A_short_service_is_offered_inside_another_visit_s_gap_when_the_setting_is_on()
    {
        await BookColourAsync(At(10, 0));
        await GapsAsync(true);

        var starts = await CutStartsAsync(GapAudience.Online);

        starts.ShouldContain(At(11, 0), "the hour the client waits is free for somebody else");
        starts.ShouldContain(At(10, 30), "flush after the first part of the colour");
        starts.ShouldNotContain(At(11, 15), "the second part of the colour starts at 11:30");
        starts.ShouldNotContain(At(10, 0), "the first part of the colour is still taken");
        starts.ShouldNotContain(At(11, 30), "the second part of the colour starts here");
        starts.ShouldContain(At(13, 0), "flush after the colour");
    }

    [Fact]
    public async Task With_the_setting_off_the_gap_counts_as_busy_exactly_as_before()
    {
        await BookColourAsync(At(10, 0));
        await GapsAsync(false);

        var starts = await CutStartsAsync(GapAudience.Online);

        starts.ShouldNotContain(At(11, 0), "the salon has not opened its gaps to clients");
        starts.ShouldNotContain(At(10, 30));
        starts.ShouldContain(At(13, 0));
    }

    [Fact]
    public void The_setting_is_off_until_the_owner_switches_it_on()
    {
        // The default, read straight from the type: a salon that has never been asked still behaves as it did.
        new BookingSettings().OnlineBookingInGaps.ShouldBeFalse();
    }

    [Fact]
    public async Task The_desk_is_offered_the_gap_whatever_the_setting_says()
    {
        await BookColourAsync(At(10, 0));
        await GapsAsync(false);

        var desk = await CutStartsAsync(GapAudience.Desk);
        var client = await CutStartsAsync(GapAudience.Online);

        desk.ShouldContain(At(11, 0), "reception can see the gap");
        client.ShouldNotContain(At(11, 0));
    }

    [Fact]
    public async Task A_visit_whose_own_gap_clears_busy_time_is_offered_when_the_setting_is_on()
    {
        // A cut at 11:00 sits where the colour's gap would be; the colour's second part starts at 11:30, so it fits.
        await BookCutAsync(At(11, 0));

        var withGaps = await InTenantAsync(sp => sp.GetRequiredService<IAvailabilityService>()
            .GetSlotsAsync(_colourId, _annaId, _day, _day, GapAudience.Online));
        await GapsAsync(true);
        var parted = await InTenantAsync(sp => sp.GetRequiredService<IAvailabilityService>()
            .GetSlotsAsync(_colourId, _annaId, _day, _day, GapAudience.Online));

        withGaps.ShouldNotContain(s => s.Start == At(10, 0), "as one solid block the colour runs over the cut");
        parted.ShouldContain(s => s.Start == At(10, 0), "part by part it does not");
    }

    [Fact]
    public async Task A_client_cannot_book_into_a_gap_while_the_setting_is_off()
    {
        await BookColourAsync(At(10, 0));
        await GapsAsync(false);

        var ex = await Should.ThrowAsync<SlotNoLongerAvailableException>(
            () => InTenantAsync(sp => sp.GetRequiredService<IBookingService>().BookAsync(
                new BookAppointmentRequest(_clientId, _annaId, _cutId, At(11, 0), AppointmentSource.Online, null, null))));
        ex.ShouldNotBeNull();

        await GapsAsync(true);
        var booked = await InTenantAsync(sp => sp.GetRequiredService<IBookingService>().BookAsync(
            new BookAppointmentRequest(_clientId, _annaId, _cutId, At(11, 0), AppointmentSource.Online, null, null)));

        booked.Start.ShouldBe(At(11, 0));
        booked.GapStart.ShouldBeNull();
    }

    [Fact]
    public async Task A_client_cannot_reschedule_into_a_gap_while_the_setting_is_off()
    {
        await BookColourAsync(At(10, 0));
        var visit = await BookCutAsync(At(13, 0), AppointmentSource.Online);
        await GapsAsync(false);

        // Both ways a client asks: "anyone", refused when the times are offered, and a named person, refused when the
        // move itself is checked. The client's page turns either refusal into "pick another time" (ADR 0021).
        var anyone = await RescheduleAsync(visit.PublicToken, null, At(11, 0));
        var byName = await RescheduleAsync(visit.PublicToken, _annaId, At(11, 0));

        anyone.Outcome.ShouldBe(PublicRescheduleOutcome.SlotTaken);
        byName.Outcome.ShouldBe(PublicRescheduleOutcome.SlotTaken);
        (await StartOfAsync(visit.Id)).ShouldBe(At(13, 0), "the visit has not moved");

        await GapsAsync(true);
        var moved = await RescheduleAsync(visit.PublicToken, null, At(11, 0));

        moved.Outcome.ShouldBe(PublicRescheduleOutcome.Moved);
        (await StartOfAsync(visit.Id)).ShouldBe(At(11, 0));
    }

    [Fact]
    public async Task MoveAsync_without_an_audience_follows_the_setting()
    {
        await BookColourAsync(At(10, 0));
        var visit = await BookCutAsync(At(13, 0));
        await GapsAsync(false);

        // A caller that does not say who is moving is held by the salon's switch: the default is the client's, not the
        // desk's, so a missing argument can never open a gap by itself.
        await Should.ThrowAsync<SlotNoLongerAvailableException>(
            () => InTenantAsync(sp => sp.GetRequiredService<IBookingService>().MoveAsync(visit.Id, _annaId, At(11, 0))));
        (await StartOfAsync(visit.Id)).ShouldBe(At(13, 0));

        await GapsAsync(true);
        var moved = await InTenantAsync(sp => sp.GetRequiredService<IBookingService>().MoveAsync(visit.Id, _annaId, At(11, 0)));

        moved.Start.ShouldBe(At(11, 0));
    }

    [Fact]
    public async Task The_desk_books_into_a_gap_whatever_the_setting_says()
    {
        await BookColourAsync(At(10, 0));
        await GapsAsync(false);

        var booked = await BookCutAsync(At(11, 0));

        booked.Start.ShouldBe(At(11, 0));
        booked.End.ShouldBe(At(11, 30));
    }

    [Fact]
    public async Task The_public_time_page_offers_the_gap_only_with_the_setting_on()
    {
        await BookColourAsync(At(10, 0));

        using var client = factory.ClientFor(Host);
        var path = $"/book/{_cutId}?date={LocalDatePattern.Iso.Format(_day)}&staff={_annaId}";

        await GapsAsync(false);
        var closed = Starts(await GetAsync(client, path));
        await GapsAsync(true);
        var open = Starts(await GetAsync(client, path));

        closed.ShouldNotContain(At(11, 0), "the client's page follows the salon's switch");
        open.ShouldContain(At(11, 0));
    }

    private Task<List<Instant>> CutStartsAsync(GapAudience audience)
        => InTenantAsync(async sp =>
        {
            var slots = await sp.GetRequiredService<IAvailabilityService>().GetSlotsAsync(_cutId, _annaId, _day, _day, audience);
            return slots.Select(s => s.Start).ToList();
        });

    private Task<Appointment> BookColourAsync(Instant start)
        => InTenantAsync(sp => sp.GetRequiredService<IBookingService>().BookAsync(
            new BookAppointmentRequest(_colourClientId, _annaId, _colourId, start, AppointmentSource.Admin, null, UserId)));

    private Task<Appointment> BookCutAsync(Instant start, AppointmentSource source = AppointmentSource.Admin)
        => InTenantAsync(sp => sp.GetRequiredService<IBookingService>().BookAsync(
            new BookAppointmentRequest(_clientId, _annaId, _cutId, start, source, null, UserId)));

    /// <summary>The client's own "change the time" link, as the page posts it (ADR 0021).</summary>
    private Task<PublicReschedule> RescheduleAsync(string? token, Guid? staffMemberId, Instant newStart)
        => InTenantAsync(sp => sp.GetRequiredService<IPublicBookingService>()
            .RescheduleByTokenAsync(token, staffMemberId, newStart));

    private Task<Instant> StartOfAsync(Guid appointmentId)
        => InTenantAsync(async sp => await sp.GetRequiredService<Salon.Data.SalonDbContext>().Appointments
            .Where(a => a.Id == appointmentId)
            .Select(a => a.Start)
            .SingleAsync());

    private Task GapsAsync(bool on) => SaveSettingsAsync(on);

    private async Task SaveSettingsAsync(bool on)
    {
        await using var scope = factory.CreateTenantScope(_tenant.Id);
        var settings = scope.ServiceProvider.GetRequiredService<ISettingService>();
        var current = await settings.LoadAsync<BookingSettings>();
        current.OnlineBookingInGaps = on;
        await settings.SaveAsync(current);
    }

    private async Task<T> InTenantAsync<T>(Func<IServiceProvider, Task<T>> action)
    {
        await using var scope = factory.CreateTenantScope(_tenant.Id);
        return await action(scope.ServiceProvider);
    }

    private async Task<(Guid ClientId, Guid ColourClientId, Guid StaffId, Guid ColourId, Guid CutId)> SeedSalonAsync(Guid tenantId)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        var db = scope.ServiceProvider.GetRequiredService<Salon.Data.SalonDbContext>();
        var anna = new StaffMember { DisplayName = "Anna", CreatedAt = SystemClock.Instance.GetCurrentInstant() };
        db.StaffMembers.Add(anna);
        foreach (var day in WorkingHoursRules.Week)
        {
            db.WorkingHours.Add(new WorkingHours { StaffMemberId = anna.Id, Day = day, Start = new LocalTime(9, 0), End = new LocalTime(17, 0) });
        }

        var colour = new Service { Name = "Colour", Duration = Duration.FromMinutes(180), Price = 90m, Currency = "GBP", ProcessingMinutes = 60, ProcessingStartsAfterMinutes = 30 };
        var cut = new Service { Name = "Cut", Duration = Duration.FromMinutes(30), Price = 20m, Currency = "GBP" };
        var client = new Client { FirstName = "Olivia", LastName = "Brown", CreatedAt = anna.CreatedAt, UpdatedAt = anna.CreatedAt };
        // The colour is somebody else's: a client cannot book themselves into their own visit online (ADR 0135 step 6).
        var colourClient = new Client { FirstName = "Maya", LastName = "Green", CreatedAt = anna.CreatedAt, UpdatedAt = anna.CreatedAt };
        db.Clients.AddRange(client, colourClient);
        db.Services.AddRange(colour, cut);
        await db.SaveChangesAsync();
        return (client.Id, colourClient.Id, anna.Id, colour.Id, cut.Id);
    }

    private static async Task<string> GetAsync(HttpClient client, string path)
    {
        var response = await client.GetAsync(new Uri(path, UriKind.Relative));
        response.StatusCode.ShouldBe(HttpStatusCode.OK, path);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    /// <summary>The starts the public time page links to, in the order shown.</summary>
    private static List<Instant> Starts(string html)
        => [.. SlotLinkPattern().Matches(html).Select(m => InstantPattern.ExtendedIso.Parse(Uri.UnescapeDataString(m.Groups["start"].Value)).Value)];

    [GeneratedRegex("href=\"/book/[^\"]*[?&]start=(?<start>[^&\"]+)[^\"]*\" data-testid=\"slot\"")]
    private static partial Regex SlotLinkPattern();

    private Instant At(int hour, int minute) => London.AtStrictly(_day.At(new LocalTime(hour, minute))).ToInstant();
}