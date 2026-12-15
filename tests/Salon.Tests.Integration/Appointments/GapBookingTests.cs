using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Npgsql;
using Salon.Core.Appointments;
using Salon.Core.Catalog;
using Salon.Core.Clients;
using Salon.Core.Staff;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Services.Appointments;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Appointments;

/// <summary>
/// ADR 0135 against Postgres: a visit keeps the processing gap of its service, the database's rule refuses two active
/// visits of one person whose staff times overlap but lets one sit inside another's gap, and a moved visit carries its
/// gap with it. The salon has one stylist (Anna, every day 09:00–17:00), one client, a 3-hour colour service whose gap
/// is the hour from 30 minutes in, and a 30-minute cut. Bookings are made for tomorrow so the notice rules never interfere.
/// </summary>
[Collection(SharedDatabase.Name)]
public class GapBookingTests(SalonWebApplicationFactory factory) : IAsyncLifetime
{
    private static readonly DateTimeZone London = DateTimeZoneProviders.Tzdb["Europe/London"];
    private static readonly Guid UserId = Guid.Parse("0190a1b2-c3d4-7e5f-8a9b-0c1d2e3f4a5d");

    private Tenant _tenant = null!;
    private Guid _clientId;
    private Guid _annaId;
    private Guid _colourId;
    private Guid _cutId;
    private LocalDate _day;

    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        _tenant = await factory.CreateTenantAsync("gap-a");
        (_clientId, _annaId, _colourId, _cutId) = await SeedSalonAsync(_tenant.Id);
        _day = SystemClock.Instance.GetCurrentInstant().InZone(London).Date.PlusDays(1);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Booking_a_colour_writes_the_gap_from_the_service()
    {
        var appointment = await BookAsync(_colourId, At(10, 0));

        appointment.Start.ShouldBe(At(10, 0));
        appointment.End.ShouldBe(At(13, 0));
        appointment.GapStart.ShouldBe(At(10, 30));
        appointment.GapEnd.ShouldBe(At(11, 30));

        // And it is in the table, not just on the entity.
        var row = await SingleAppointmentAsync();
        row.GapStart.ShouldBe(At(10, 30));
        row.GapEnd.ShouldBe(At(11, 30));
    }

    [Fact]
    public async Task Booking_a_service_without_processing_time_keeps_no_gap()
    {
        var appointment = await BookAsync(_cutId, At(10, 0));

        appointment.GapStart.ShouldBeNull();
        appointment.GapEnd.ShouldBeNull();
    }

    [Fact]
    public async Task A_person_who_does_the_colour_in_45_minutes_gets_no_gap()
    {
        // ADR 0018: the person's own duration is shorter than the service's window (30 + 60 = 90 minutes).
        await using (var scope = factory.CreateTenantScope(_tenant.Id))
        {
            var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
            db.StaffServiceOverrides.Add(new StaffServiceOverride { StaffMemberId = _annaId, ServiceId = _colourId, Duration = Duration.FromMinutes(45) });
            await db.SaveChangesAsync();
        }

        var appointment = await BookAsync(_colourId, At(10, 0));

        appointment.DurationMinutes.ShouldBe(45);
        appointment.GapStart.ShouldBeNull();
        appointment.GapEnd.ShouldBeNull();
    }

    [Fact]
    public async Task A_visit_can_sit_inside_another_visit_s_gap()
    {
        await using var connection = new NpgsqlConnection(SalonWebApplicationFactory.TestConnectionString);
        await connection.OpenAsync();
        await InsertRawAsync(connection, _colourId, At(10, 0), At(13, 0), AppointmentStatus.Booked, At(10, 30), At(11, 30));
        await InsertRawAsync(connection, _cutId, At(11, 0), At(11, 30), AppointmentStatus.Booked);

        var count = await InTenantAsync(sp => sp.GetRequiredService<SalonDbContext>().Appointments.CountAsync());
        count.ShouldBe(2);
    }

    [Fact]
    public async Task A_visit_over_the_first_part_is_refused()
    {
        await using var connection = new NpgsqlConnection(SalonWebApplicationFactory.TestConnectionString);
        await connection.OpenAsync();
        await InsertRawAsync(connection, _colourId, At(10, 0), At(13, 0), AppointmentStatus.Booked, At(10, 30), At(11, 30));

        var ex = await Should.ThrowAsync<PostgresException>(() => InsertRawAsync(connection, _cutId, At(10, 15), At(10, 45), AppointmentStatus.Booked));
        ex.SqlState.ShouldBe(PostgresErrorCodes.ExclusionViolation);
        ex.ConstraintName.ShouldBe("ex_appointments_staff_time");
    }

    [Fact]
    public async Task A_visit_over_the_second_part_is_refused()
    {
        await using var connection = new NpgsqlConnection(SalonWebApplicationFactory.TestConnectionString);
        await connection.OpenAsync();
        await InsertRawAsync(connection, _colourId, At(10, 0), At(13, 0), AppointmentStatus.Booked, At(10, 30), At(11, 30));

        var ex = await Should.ThrowAsync<PostgresException>(() => InsertRawAsync(connection, _cutId, At(11, 45), At(12, 15), AppointmentStatus.Booked));
        ex.SqlState.ShouldBe(PostgresErrorCodes.ExclusionViolation);
        ex.ConstraintName.ShouldBe("ex_appointments_staff_time");
    }

    [Fact]
    public async Task Two_solid_visits_still_cannot_overlap()
    {
        await using var connection = new NpgsqlConnection(SalonWebApplicationFactory.TestConnectionString);
        await connection.OpenAsync();
        await InsertRawAsync(connection, _cutId, At(10, 0), At(10, 30), AppointmentStatus.Booked);

        var ex = await Should.ThrowAsync<PostgresException>(() => InsertRawAsync(connection, _cutId, At(10, 15), At(10, 45), AppointmentStatus.Confirmed));
        ex.SqlState.ShouldBe(PostgresErrorCodes.ExclusionViolation);
        ex.ConstraintName.ShouldBe("ex_appointments_staff_time");
    }

    [Fact]
    public async Task A_cancelled_visit_frees_its_gap()
    {
        await using var connection = new NpgsqlConnection(SalonWebApplicationFactory.TestConnectionString);
        await connection.OpenAsync();
        await InsertRawAsync(connection, _colourId, At(10, 0), At(13, 0), AppointmentStatus.CancelledByClient, At(10, 30), At(11, 30));
        await InsertRawAsync(connection, _cutId, At(11, 0), At(11, 30), AppointmentStatus.Booked);

        var count = await InTenantAsync(sp => sp.GetRequiredService<SalonDbContext>().Appointments.CountAsync());
        count.ShouldBe(2);
    }

    [Fact]
    public async Task Moving_a_visit_carries_its_gap()
    {
        var booked = await BookAsync(_colourId, At(10, 0));

        await InTenantAsync(sp => sp.GetRequiredService<IBookingService>().MoveAsync(booked.Id, _annaId, At(14, 0), UserId));

        var moved = await SingleAppointmentAsync();
        moved.Start.ShouldBe(At(14, 0));
        moved.End.ShouldBe(At(17, 0));
        moved.GapStart.ShouldBe(At(14, 30));
        moved.GapEnd.ShouldBe(At(15, 30));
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

    private Task<Appointment> BookAsync(Guid serviceId, Instant start)
        => InTenantAsync(sp => sp.GetRequiredService<IBookingService>().BookAsync(
            new BookAppointmentRequest(_clientId, _annaId, serviceId, start, AppointmentSource.Admin, null, UserId)));

    private Task<Appointment> SingleAppointmentAsync()
        => InTenantAsync(async sp => await sp.GetRequiredService<SalonDbContext>().Appointments.AsNoTracking().SingleAsync());

    private async Task<T> InTenantAsync<T>(Func<IServiceProvider, Task<T>> action)
    {
        await using var scope = factory.CreateTenantScope(_tenant.Id);
        return await action(scope.ServiceProvider);
    }

    private async Task InsertRawAsync(NpgsqlConnection connection, Guid serviceId, Instant start, Instant end, AppointmentStatus status, Instant? gapStart = null, Instant? gapEnd = null)
    {
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO salon.appointments
                (id, tenant_id, client_id, staff_member_id, service_id, start_at, end_at, gap_start_at, gap_end_at, status, source, price_amount, currency, duration_minutes, created_at)
            VALUES (@id, @tenant, @client, @staff, @service, @start, @end, @gapStart, @gapEnd, @status, 2, 20.00, 'GBP', 30, now())
            """, connection);
        command.Parameters.AddWithValue("id", Guid.CreateVersion7());
        command.Parameters.AddWithValue("tenant", _tenant.Id);
        command.Parameters.AddWithValue("client", _clientId);
        command.Parameters.AddWithValue("staff", _annaId);
        command.Parameters.AddWithValue("service", serviceId);
        command.Parameters.AddWithValue("start", start.ToDateTimeUtc());
        command.Parameters.AddWithValue("end", end.ToDateTimeUtc());
        command.Parameters.AddWithValue("gapStart", (object?)gapStart?.ToDateTimeUtc() ?? DBNull.Value);
        command.Parameters.AddWithValue("gapEnd", (object?)gapEnd?.ToDateTimeUtc() ?? DBNull.Value);
        command.Parameters.AddWithValue("status", (int)status);
        await command.ExecuteNonQueryAsync();
    }

    private Instant At(int hour, int minute) => London.AtLeniently(_day.At(new LocalTime(hour, minute))).ToInstant();
}