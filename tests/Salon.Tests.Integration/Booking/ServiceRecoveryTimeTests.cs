using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Salon.Core.Appointments;
using Salon.Core.Catalog;
using Salon.Core.Clients;
using Salon.Core.Settings;
using Salon.Core.Staff;
using Salon.Core.Tenancy;
using Salon.Services.Appointments;
using Salon.Services.Availability;
using Salon.Services.Settings;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Booking;

/// <summary>
/// A service's own recovery time (<see cref="Service.BufferAfterMinutes"/>, the glossary's "przerwa techniczna") keeps
/// the person busy after it, as the service form promises: after a visit already booked, after the visit being offered,
/// and inside working hours. With a salon-wide buffer as well, the longer of the two counts, not both. Anna works every
/// day 09:00–17:00; nails take 45 minutes and 15 to clear up; a cut takes 30 and none. Bookings are for tomorrow, on
/// the plain 15-minute grid, so notice and tidy start times never interfere.
/// </summary>
[Collection(SharedDatabase.Name)]
public class ServiceRecoveryTimeTests(SalonWebApplicationFactory factory) : IAsyncLifetime
{
    private static readonly DateTimeZone London = DateTimeZoneProviders.Tzdb["Europe/London"];

    private Tenant _tenant = null!;
    private Guid _clientId;
    private Guid _annaId;
    private Guid _nailsId;
    private Guid _cutId;
    private LocalDate _day;

    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        _tenant = await factory.CreateTenantAsync("recovery");
        (_clientId, _annaId, _nailsId, _cutId) = await SeedSalonAsync(_tenant.Id);
        _day = SystemClock.Instance.GetCurrentInstant().InZone(London).Date.PlusDays(1);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task A_booked_visit_keeps_its_service_s_recovery_time_after_it()
    {
        await BookAsync(_nailsId, At(10, 0));

        var starts = await StartsAsync(_cutId);

        starts.ShouldNotContain(At(10, 45), "Anna is clearing up after the nails until 11:00");
        starts.ShouldContain(At(11, 0));
    }

    [Fact]
    public async Task The_service_being_offered_brings_its_own_recovery_time()
    {
        await BookAsync(_cutId, At(11, 0));

        var starts = await StartsAsync(_nailsId);

        starts.ShouldContain(At(10, 0), "nails 10:00–10:45, clear up until 11:00, the cut starts at 11:00");
        starts.ShouldNotContain(At(10, 15), "the clearing up would run into the cut");
        starts.ShouldContain(At(16, 0), "the clearing up ends at 17:00");
        starts.ShouldNotContain(At(16, 15), "the clearing up would run past the end of Anna's day");
    }

    [Fact]
    public async Task With_a_salon_wide_buffer_as_well_the_longer_of_the_two_counts_not_both()
    {
        await BufferAsync(30);
        await BookAsync(_nailsId, At(10, 0));

        var starts = await StartsAsync(_cutId);

        starts.ShouldNotContain(At(11, 0), "the salon keeps 30 minutes after every visit, longer than the nails' own 15");
        starts.ShouldContain(At(11, 15), "30 minutes, not 30 and 15");
    }

    [Fact]
    public async Task A_visit_of_several_services_keeps_the_longest_recovery_time_of_its_services_after_it()
    {
        await BookAsync(_cutId, At(12, 0));

        var starts = await InTenantAsync(async sp => (await sp.GetRequiredService<IAvailabilityService>()
            .GetVisitSlotsAsync([_nailsId, _cutId], _annaId, _day, _day, GapAudience.Desk)).Select(s => s.Start).ToList());

        starts.ShouldContain(At(10, 30), "nails and a cut 10:30–11:45, then 15 minutes, and the 12:00 cut");
        starts.ShouldNotContain(At(10, 45), "the 15 minutes after would run into the 12:00 cut");
    }

    [Fact]
    public async Task The_desk_cannot_book_into_another_visit_s_recovery_time()
    {
        await BookAsync(_nailsId, At(10, 0));

        await Should.ThrowAsync<SlotNoLongerAvailableException>(() => BookAsync(_cutId, At(10, 45)));
    }

    [Fact]
    public async Task Stretching_a_gap_keeps_the_visit_s_own_recovery_time_clear()
    {
        // ADR 0135 step 5 with ADR 0136: a colour 10:00–11:00 (gap 10:15–10:45) with 15 minutes to clear up; a cut at
        // 11:30. Stretching the gap by 15 minutes ends the colour at 11:15, clear by 11:30: fine. By 30, the clearing up
        // would run into the cut.
        var colourId = await InTenantAsync(async sp =>
        {
            var db = sp.GetRequiredService<Salon.Data.SalonDbContext>();
            var colour = new Service { Name = "Toner", Duration = Duration.FromMinutes(60), Price = 40m, Currency = "GBP", ProcessingStartsAfterMinutes = 15, ProcessingMinutes = 30, BufferAfterMinutes = 15 };
            db.Services.Add(colour);
            await db.SaveChangesAsync();
            return colour.Id;
        });
        var visit = await BookAsync(colourId, At(10, 0));
        await BookAsync(_cutId, At(11, 30));

        await Should.ThrowAsync<SlotNoLongerAvailableException>(() => InTenantAsync(sp => sp.GetRequiredService<IBookingService>().ChangeGapAsync(visit.Id, 60, null)));
        var stretched = await InTenantAsync(sp => sp.GetRequiredService<IBookingService>().ChangeGapAsync(visit.Id, 45, null));

        stretched.End.ShouldBe(At(11, 15));
    }

    private Task<List<Instant>> StartsAsync(Guid serviceId)
        => InTenantAsync(async sp => (await sp.GetRequiredService<IAvailabilityService>()
            .GetSlotsAsync(serviceId, _annaId, _day, _day, null, SlotRule.Grid, GapAudience.Desk)).Select(s => s.Start).ToList());

    private Task<Appointment> BookAsync(Guid serviceId, Instant start)
        => InTenantAsync(sp => sp.GetRequiredService<IBookingService>().BookAsync(
            new BookAppointmentRequest(_clientId, _annaId, serviceId, start, AppointmentSource.Admin, null, null)));

    private async Task BufferAsync(int minutes)
    {
        await using var scope = factory.CreateTenantScope(_tenant.Id);
        var settings = scope.ServiceProvider.GetRequiredService<ISettingService>();
        var current = await settings.LoadAsync<BookingSettings>();
        current.BufferAfterMinutes = minutes;
        await settings.SaveAsync(current);
    }

    private async Task<T> InTenantAsync<T>(Func<IServiceProvider, Task<T>> action)
    {
        await using var scope = factory.CreateTenantScope(_tenant.Id);
        return await action(scope.ServiceProvider);
    }

    private async Task<(Guid ClientId, Guid StaffId, Guid NailsId, Guid CutId)> SeedSalonAsync(Guid tenantId)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        var db = scope.ServiceProvider.GetRequiredService<Salon.Data.SalonDbContext>();
        var now = SystemClock.Instance.GetCurrentInstant();
        var anna = new StaffMember { DisplayName = "Anna", CreatedAt = now };
        db.StaffMembers.Add(anna);
        foreach (var day in WorkingHoursRules.Week)
        {
            db.WorkingHours.Add(new WorkingHours { StaffMemberId = anna.Id, Day = day, Start = new LocalTime(9, 0), End = new LocalTime(17, 0) });
        }

        var nails = new Service { Name = "Nails", Duration = Duration.FromMinutes(45), Price = 30m, Currency = "GBP", BufferAfterMinutes = 15 };
        var cut = new Service { Name = "Cut", Duration = Duration.FromMinutes(30), Price = 20m, Currency = "GBP" };
        var client = new Client { FirstName = "Olivia", LastName = "Brown", CreatedAt = now, UpdatedAt = now };
        db.Clients.Add(client);
        db.Services.AddRange(nails, cut);
        await db.SaveChangesAsync();
        return (client.Id, anna.Id, nails.Id, cut.Id);
    }

    private Instant At(int hour, int minute) => London.AtStrictly(_day.At(new LocalTime(hour, minute))).ToInstant();
}