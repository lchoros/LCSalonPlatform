using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Salon.Core.Appointments;
using Salon.Core.Catalog;
using Salon.Core.Clients;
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
/// ADR 0160: the notice a salon asks for is for clients booking online; the desk may use any free time that has not begun.
/// The salon asks for three days here and the visits are for tomorrow, so the tests mean the same at every hour of the day.
/// </summary>
[Collection(SharedDatabase.Name)]
public class DeskShortNoticeTests(SalonWebApplicationFactory factory) : IAsyncLifetime
{
    private static readonly DateTimeZone London = DateTimeZoneProviders.Tzdb["Europe/London"];
    private static readonly Guid UserId = Guid.Parse("0190a1b2-c3d4-7e5f-8a9b-0c1d2e3f4a6e");

    private Tenant _tenant = null!;
    private Guid _clientId;
    private Guid _annaId;
    private Guid _colourId;
    private Guid _cutId;
    private LocalDate _day;

    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        _tenant = await factory.CreateTenantAsync("notice-a");
        (_clientId, _annaId, _colourId, _cutId) = await SeedSalonAsync(_tenant.Id);
        await InTenantAsync(async services =>
        {
            await services.GetRequiredService<ISettingService>().SaveAsync(new BookingSettings { MinNoticeMinutes = 3 * 24 * 60 });
            return true;
        });
        _day = SystemClock.Instance.GetCurrentInstant().InZone(London).Date.PlusDays(1);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task The_desk_is_offered_times_inside_the_notice_and_a_client_online_is_not()
    {
        (await TimesAsync(_day, GapAudience.Desk)).ShouldContain(At(10, 0));
        (await TimesAsync(_day, GapAudience.Online)).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_visit_of_several_services_follows_the_same_rule()
    {
        VisitPart[] parts = [new(_cutId, _annaId), new(_colourId, null)];

        (await InTenantAsync(s => s.GetRequiredService<IAvailabilityService>().GetVisitPlanAsync(parts, _day, _day, GapAudience.Desk))).ShouldContain(v => v.Start == At(10, 0));
        (await InTenantAsync(s => s.GetRequiredService<IAvailabilityService>().GetVisitPlanAsync(parts, _day, _day, GapAudience.Online))).ShouldBeEmpty();
    }

    [Fact]
    public async Task The_desk_books_inside_the_notice_and_a_client_online_is_refused()
    {
        await Should.ThrowAsync<SlotNoLongerAvailableException>(() => BookAsync(AppointmentSource.Online));

        (await BookAsync(AppointmentSource.Admin)).Start.ShouldBe(At(10, 0));
    }

    [Fact]
    public async Task The_diary_moves_a_visit_to_a_time_inside_the_notice_and_a_client_online_cannot()
    {
        var visit = await BookAsync(AppointmentSource.Admin);

        await Should.ThrowAsync<SlotNoLongerAvailableException>(() => MoveAsync(visit.Id, At(14, 0), GapAudience.Online));

        (await MoveAsync(visit.Id, At(14, 0), GapAudience.Desk)).Start.ShouldBe(At(14, 0));
    }

    [Fact]
    public async Task The_desk_is_not_offered_a_time_that_has_gone()
        => (await TimesAsync(_day.PlusDays(-2), GapAudience.Desk)).ShouldBeEmpty();

    private Instant At(int hour, int minute) => London.AtLeniently(_day.At(new LocalTime(hour, minute))).ToInstant();

    private Task<List<Instant>> TimesAsync(LocalDate day, GapAudience audience)
        => InTenantAsync(async s => (await s.GetRequiredService<IAvailabilityService>().GetSlotsAsync(_cutId, _annaId, day, day, audience)).Select(t => t.Start).ToList());

    private Task<Appointment> BookAsync(AppointmentSource source)
        => InTenantAsync(s => s.GetRequiredService<IBookingService>().BookAsync(new BookAppointmentRequest(_clientId, _annaId, _cutId, At(10, 0), source, null, UserId)));

    private Task<Appointment> MoveAsync(Guid id, Instant start, GapAudience audience)
        => InTenantAsync(s => s.GetRequiredService<IBookingService>().MoveAsync(id, _annaId, start, UserId, audience));

    private async Task<T> InTenantAsync<T>(Func<IServiceProvider, Task<T>> action)
    {
        await using var scope = factory.CreateTenantScope(_tenant.Id);
        return await action(scope.ServiceProvider);
    }

    private async Task<(Guid ClientId, Guid StaffId, Guid ColourId, Guid CutId)> SeedSalonAsync(Guid tenantId)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
        var anna = new StaffMember { DisplayName = "Anna", CreatedAt = SystemClock.Instance.GetCurrentInstant() };
        db.StaffMembers.Add(anna);
        foreach (var day in WorkingHoursRules.Week)
        {
            db.WorkingHours.Add(new WorkingHours { StaffMemberId = anna.Id, Day = day, Start = new LocalTime(9, 0), End = new LocalTime(17, 0) });
        }

        var colour = new Service { Name = "Colour", Duration = Duration.FromMinutes(180), Price = 90m, Currency = "GBP", ProcessingMinutes = 60, ProcessingStartsAfterMinutes = 30 };
        var cut = new Service { Name = "Cut", Duration = Duration.FromMinutes(30), Price = 20m, Currency = "GBP" };
        var client = new Client { FirstName = "Olivia", LastName = "Brown", CreatedAt = anna.CreatedAt, UpdatedAt = anna.CreatedAt };
        db.Clients.Add(client);
        db.Services.AddRange(colour, cut);
        await db.SaveChangesAsync();
        return (client.Id, anna.Id, colour.Id, cut.Id);
    }

}
