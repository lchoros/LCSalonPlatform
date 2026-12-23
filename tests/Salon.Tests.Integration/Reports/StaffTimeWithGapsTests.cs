using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Salon.Core.Appointments;
using Salon.Core.Catalog;
using Salon.Core.Clients;
using Salon.Core.Staff;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Services.Reports;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Reports;

/// <summary>
/// A person's booked time counts what they actually do (ADR 0135): a three-hour colour with an hour of processing is two
/// hours of Anna's time, and a cut she does in that hour is one more, so the two visits fill three hours of her day, not
/// four. The dashboard's occupancy (ADR 0084) and the report's utilisation (ADR 0026) say the same. Anna works
/// 09:00–17:00 every day (480 minutes).
/// </summary>
[Collection(SharedDatabase.Name)]
public class StaffTimeWithGapsTests(SalonWebApplicationFactory factory) : IAsyncLifetime
{
    private static readonly DateTimeZone London = DateTimeZoneProviders.Tzdb["Europe/London"];

    private Tenant _tenant = null!;
    private Guid _annaId;

    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        _tenant = await factory.CreateTenantAsync("gap-time");
        await SeedTodayAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task The_dashboard_counts_a_visit_in_another_s_gap_once()
    {
        var glance = await ScopedAsync<ITodayService, TodayGlance>(s => s.GetAsync(new TodayRequest(ClientNames: false, Money: false)));

        var anna = glance.Staff.ShouldHaveSingleItem();
        anna.StaffMemberId.ShouldBe(_annaId);
        anna.BookedMinutes.ShouldBe(180, "120 of the colour's 180 minutes, and the 60-minute cut in its gap");
        anna.WorkingMinutes.ShouldBe(480);
        anna.Utilisation.ShouldBe(37.5m);
    }

    [Fact]
    public async Task The_report_counts_a_visit_in_another_s_gap_once()
    {
        var today = SystemClock.Instance.GetCurrentInstant().InZone(London).Date;

        var report = await ScopedAsync<IReportService, SalonReport>(s => s.GetAsync(null, today, today));

        var anna = report.Staff.ShouldHaveSingleItem();
        anna.BookedMinutes.ShouldBe(180);
        anna.Utilisation.ShouldBe(37.5m);
    }

    private async Task<T> ScopedAsync<TService, T>(Func<TService, Task<T>> act)
        where TService : notnull
    {
        await using var scope = factory.CreateTenantScope(_tenant.Id);
        return await act(scope.ServiceProvider.GetRequiredService<TService>());
    }

    /// <summary>
    /// The visits are written straight to the table, as the other report tests do, at fixed times of today whatever the
    /// clock says: a colour 10:00–13:00 with its gap 11:00–12:00, and a cut 11:00–12:00 in that gap.
    /// </summary>
    private async Task SeedTodayAsync()
    {
        await using var scope = factory.CreateTenantScope(_tenant.Id);
        var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
        var now = SystemClock.Instance.GetCurrentInstant();
        var today = now.InZone(London).Date;
        Instant At(int hour) => London.AtLeniently(today.At(new LocalTime(hour, 0))).ToInstant();

        var anna = new StaffMember { DisplayName = "Anna", Colour = "#7C3AED", SortOrder = 1, CreatedAt = now };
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

        db.Appointments.Add(Visit(olivia.Id, colour.Id, At(10), 180, At(11), At(12)));
        db.Appointments.Add(Visit(maya.Id, cut.Id, At(11), 60, null, null));
        await db.SaveChangesAsync();
        _annaId = anna.Id;

        Appointment Visit(Guid clientId, Guid serviceId, Instant start, int minutes, Instant? gapStart, Instant? gapEnd) => new()
        {
            TenantId = _tenant.Id,
            ClientId = clientId,
            StaffMemberId = anna.Id,
            ServiceId = serviceId,
            Start = start,
            End = start.Plus(Duration.FromMinutes(minutes)),
            GapStart = gapStart,
            GapEnd = gapEnd,
            Status = AppointmentStatus.Confirmed,
            Source = AppointmentSource.Admin,
            PriceAmount = minutes == 180 ? 90m : 30m,
            Currency = "GBP",
            DurationMinutes = minutes,
            CreatedAt = now,
        };
    }
}