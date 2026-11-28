using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Salon.Core.Staff;
using Salon.Data;
using Salon.Services.Seeding;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Seeding;

/// <summary>
/// The demo staff of ADR 0010 and ADR 0100: six people with the stated rota on a fresh salon, the same six added once
/// to an existing demo salon that has none, and nothing touched when staff already exist.
/// </summary>
[Collection(SharedDatabase.Name)]
public class DemoSeederStaffTests(SalonWebApplicationFactory factory) : IAsyncLifetime
{
    private static readonly string[] Team = ["Anna Kowalska", "Tom Reed", "Priya Shah", "Ella Morgan", "Marek Nowicki", "Grace Okafor"];

    public Task InitializeAsync() => factory.ResetDatabaseAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task A_fresh_demo_salon_gets_six_staff_with_their_weekly_hours()
    {
        (await SeedAsync()).ShouldBeTrue();
        var tenantId = await TenantIdAsync();

        var staff = await StaffAsync(tenantId);
        staff.Select(s => s.DisplayName).ShouldBe(Team);
        staff.Select(s => s.SortOrder).ShouldBe([1, 2, 3, 4, 5, 6]);
        staff.ShouldAllBe(s => s.TenantId == tenantId && s.IsActive && s.IsBookable && s.UserId == null);
        staff.Select(s => s.Colour).Distinct().Count().ShouldBe(6);
        staff.ShouldAllBe(s => StaffMember.IsValidColour(s.Colour));
        staff.ShouldAllBe(s => s.CreatedAt > Instant.MinValue);

        var hours = await HoursAsync(tenantId);
        hours.ShouldAllBe(h => h.TenantId == tenantId);

        var anna = Rota(hours, staff[0].Id);
        anna.Keys.ShouldBe([IsoDayOfWeek.Tuesday, IsoDayOfWeek.Wednesday, IsoDayOfWeek.Thursday, IsoDayOfWeek.Friday, IsoDayOfWeek.Saturday]);
        anna.Values.ShouldAllBe(ranges => ranges.Count == 1 && ranges[0] == Range(10, 18));

        var tom = Rota(hours, staff[1].Id);
        tom.Keys.ShouldBe([IsoDayOfWeek.Monday, IsoDayOfWeek.Tuesday, IsoDayOfWeek.Wednesday, IsoDayOfWeek.Thursday, IsoDayOfWeek.Friday]);
        tom.Values.ShouldAllBe(ranges => ranges.Count == 2 && ranges[0] == Range(9, 13) && ranges[1] == Range(14, 17));

        var priya = Rota(hours, staff[2].Id);
        priya.Keys.ShouldBe([IsoDayOfWeek.Monday, IsoDayOfWeek.Wednesday, IsoDayOfWeek.Friday]);
        priya.Values.ShouldAllBe(ranges => ranges.Count == 1 && ranges[0] == Range(9, 15));

        // A junior stylist at weekends, a second barber on late shifts, a brow-and-lash technician three days a week.
        var ella = Rota(hours, staff[3].Id);
        ella.Keys.ShouldBe([IsoDayOfWeek.Saturday, IsoDayOfWeek.Sunday]);
        ella.Values.ShouldAllBe(ranges => ranges.Count == 1 && ranges[0] == Range(9, 17));

        var marek = Rota(hours, staff[4].Id);
        marek.Keys.ShouldBe([IsoDayOfWeek.Wednesday, IsoDayOfWeek.Thursday, IsoDayOfWeek.Friday, IsoDayOfWeek.Saturday]);
        marek.Values.ShouldAllBe(ranges => ranges.Count == 1 && ranges[0] == Range(12, 20));

        var grace = Rota(hours, staff[5].Id);
        grace.Keys.ShouldBe([IsoDayOfWeek.Tuesday, IsoDayOfWeek.Thursday, IsoDayOfWeek.Saturday]);
        grace.Values.ShouldAllBe(ranges => ranges.Count == 1 && ranges[0] == new TimeRange(new LocalTime(9, 30), new LocalTime(16, 30)));

        hours.Count.ShouldBe(5 + 10 + 3 + 2 + 4 + 3);
    }

    [Fact]
    public async Task An_existing_demo_salon_without_staff_receives_the_six_once_and_keeps_its_catalogue()
    {
        await SeedAsync();
        var tenantId = await TenantIdAsync();
        await using (var scope = factory.CreateTenantScope(tenantId))
        {
            var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
            db.Appointments.RemoveRange(await db.Appointments.ToListAsync()); // appointments hold their staff member (Restrict)
            db.StaffMembers.RemoveRange(await db.StaffMembers.ToListAsync());
            db.Services.Remove(await db.Services.SingleAsync(s => s.Name == "WAXING03: Ear Wax"));
            await db.SaveChangesAsync();
        }
        (await HoursAsync(tenantId)).ShouldBeEmpty("deleting a person cascades to their rota");

        (await SeedAsync()).ShouldBeFalse("the tenant already existed");

        (await StaffAsync(tenantId)).Select(s => s.DisplayName).ShouldBe(Team);
        (await HoursAsync(tenantId)).Count.ShouldBe(27);
        await using (var scope = factory.CreateTenantScope(tenantId))
        {
            (await scope.ServiceProvider.GetRequiredService<SalonDbContext>().Services.CountAsync()).ShouldBe(65, "the catalogue is never re-seeded");
        }

        (await SeedAsync()).ShouldBeFalse();
        (await StaffAsync(tenantId)).Count.ShouldBe(6, "seeding again adds nobody");
    }

    [Fact]
    public async Task A_salon_that_already_has_staff_is_left_alone()
    {
        await SeedAsync();
        var tenantId = await TenantIdAsync();
        await using (var scope = factory.CreateTenantScope(tenantId))
        {
            var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
            db.Appointments.RemoveRange(await db.Appointments.ToListAsync());
            db.StaffMembers.RemoveRange(await db.StaffMembers.Where(s => s.DisplayName != "Tom Reed").ToListAsync());
            await db.SaveChangesAsync();
        }

        (await SeedAsync()).ShouldBeFalse();

        (await StaffAsync(tenantId)).Select(s => s.DisplayName).ShouldBe(["Tom Reed"]);
        (await HoursAsync(tenantId)).Count.ShouldBe(10);
    }

    private static TimeRange Range(int fromHour, int toHour) => new(new LocalTime(fromHour, 0), new LocalTime(toHour, 0));

    private static SortedDictionary<IsoDayOfWeek, List<TimeRange>> Rota(IEnumerable<WorkingHours> hours, Guid staffId)
        => new(hours.Where(h => h.StaffMemberId == staffId)
            .GroupBy(h => h.Day)
            .ToDictionary(g => g.Key, g => g.OrderBy(h => h.Start).Select(h => h.Range).ToList()));

    private async Task<bool> SeedAsync()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<DemoSeeder>().SeedAsync();
    }

    private async Task<Guid> TenantIdAsync()
    {
        await using var scope = factory.CreateTenantScope(null);
        return (await scope.ServiceProvider.GetRequiredService<SalonDbContext>().Tenants.AsNoTracking().SingleAsync(t => t.Slug == DemoSeeder.Slug)).Id;
    }

    private async Task<List<StaffMember>> StaffAsync(Guid tenantId)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        return await scope.ServiceProvider.GetRequiredService<SalonDbContext>().StaffMembers.AsNoTracking().OrderBy(s => s.SortOrder).ToListAsync();
    }

    private async Task<List<WorkingHours>> HoursAsync(Guid tenantId)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        return await scope.ServiceProvider.GetRequiredService<SalonDbContext>().WorkingHours.AsNoTracking().ToListAsync();
    }
}