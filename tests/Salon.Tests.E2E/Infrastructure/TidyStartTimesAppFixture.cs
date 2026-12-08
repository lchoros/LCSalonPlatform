using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Salon.Core.Appointments;
using Salon.Core.Settings;
using Salon.Core.Staff;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Services.Settings;

namespace Salon.Tests.E2E.Infrastructure;

/// <summary>
/// The E2E host with one salon arranged for start times that suit the diary (ADR 0111): one person who works every
/// day 09:00–17:00, one 30-minute service, a visit tomorrow 09:00–10:20 that the desk lengthened, and the setting on.
/// </summary>
public sealed class TidyStartTimesAppFixture : KestrelAppFixture
{
    public static readonly DateTimeZone London = DateTimeZoneProviders.Tzdb["Europe/London"];

    /// <summary>Arranges the salon and returns its service and the day of the visit.</summary>
    public async Task<(Guid ServiceId, LocalDate Day)> UseTidySalonAsync(string slug, string name)
    {
        await ClearBookingDataAsync(slug);
        var tenantId = await EnsureTenantAsync(slug, name, [("Cut", 30, 20m)]);
        await UseDefaultSettingsAsync(tenantId);
        var day = SystemClock.Instance.GetCurrentInstant().InZone(London).Date.PlusDays(1);

        using var scope = HostServices.CreateScope();
        scope.ServiceProvider.GetRequiredService<IMutableTenantContext>().SetTenant(tenantId);
        var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
        await db.ConsultationRecords.ExecuteDeleteAsync();
        db.Appointments.RemoveRange(await db.Appointments.ToListAsync());
        db.StaffMembers.RemoveRange(await db.StaffMembers.ToListAsync());
        db.Clients.RemoveRange(await db.Clients.ToListAsync());
        await db.SaveChangesAsync();

        var now = SystemClock.Instance.GetCurrentInstant();
        var anna = new StaffMember { DisplayName = "Anna Kowalska", Colour = "#BE185D", SortOrder = 1, CreatedAt = now };
        db.StaffMembers.Add(anna);
        var order = 0;
        foreach (var weekday in WorkingHoursRules.Week)
        {
            db.WorkingHours.Add(new WorkingHours { StaffMemberId = anna.Id, Day = weekday, Start = new LocalTime(9, 0), End = new LocalTime(17, 0), SortOrder = ++order });
        }

        var service = await db.Services.AsNoTracking().SingleAsync();
        var client = new Core.Clients.Client { FirstName = "Grace", LastName = "Hall", CreatedAt = now, UpdatedAt = now };
        db.Clients.Add(client);
        var start = London.AtStrictly(day.At(new LocalTime(9, 0))).ToInstant();
        var visit = new Appointment
        {
            TenantId = tenantId,
            ClientId = client.Id,
            StaffMemberId = anna.Id,
            ServiceId = service.Id,
            Start = start,
            End = start + Duration.FromMinutes(80),
            Status = AppointmentStatus.Booked,
            Source = AppointmentSource.Admin,
            PriceAmount = service.Price,
            Currency = service.Currency,
            DurationMinutes = 80,
            CreatedAt = now,
        };
        db.Appointments.Add(visit);
        db.AppointmentStatusChanges.Add(new AppointmentStatusChange { TenantId = tenantId, AppointmentId = visit.Id, To = AppointmentStatus.Booked, At = now });
        await db.SaveChangesAsync();

        var settings = scope.ServiceProvider.GetRequiredService<ISettingService>();
        var booking = await settings.LoadAsync<BookingSettings>();
        booking.TidyStartTimes = true;
        await settings.SaveAsync(booking);
        return (service.Id, day);
    }
}