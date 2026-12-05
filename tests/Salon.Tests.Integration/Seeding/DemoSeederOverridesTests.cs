using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Salon.Core.Catalog;
using Salon.Data;
using Salon.Services.Catalog;
using Salon.Services.Seeding;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Seeding;

/// <summary>
/// The demo staff overrides of ADR 0018: Anna Kowalska is slower and dearer on a scissor cut and Priya Shah (the nail
/// technician) does not offer it; the three who joined in ADR 0100 each do a part of the list and are marked as not
/// offering the rest. Added once on a fresh salon, once to an existing demo salon that has none, and never twice.
/// </summary>
[Collection(SharedDatabase.Name)]
public class DemoSeederOverridesTests(SalonWebApplicationFactory factory) : IAsyncLifetime
{
    /// <summary>
    /// Anna's price, Priya's "no" and, of the 66 demo services, the 49 the junior stylist does not do (she does 17 cuts,
    /// blow-dries and children's services), the 59 the second barber does not do (he does the 7 men's and boy's services)
    /// and the 49 the brow-and-lash technician does not do (she does the 17 brow, lash and waxing services).
    /// </summary>
    private const int AllOverrides = 2 + 49 + 59 + 49;

    public Task InitializeAsync() => factory.ResetDatabaseAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task A_fresh_demo_salon_gets_one_slower_dearer_stylist_and_one_person_who_does_not_offer_a_service()
    {
        (await SeedAsync()).ShouldBeTrue();
        var tenantId = await TenantIdAsync();

        var rows = await OverridesAsync(tenantId);
        rows.Count.ShouldBe(AllOverrides);
        rows.ShouldAllBe(o => o.Row.TenantId == tenantId);
        var (anna, priya) = (rows.Single(o => o.Staff == "Anna Kowalska"), rows.Single(o => o.Staff == "Priya Shah"));
        rows.Count(o => o.Staff == "Tom Reed").ShouldBe(0, "Tom does everything at the list price");
        anna.Service.ShouldBe("HAIR MEN 17: Haircut Scissors");
        anna.Row.Offers.ShouldBeTrue();
        anna.Row.Duration.ShouldBe(Duration.FromMinutes(45));
        anna.Row.Price.ShouldBe(18m);
        priya.Service.ShouldBe("HAIR MEN 17: Haircut Scissors");
        priya.Row.Offers.ShouldBeFalse();
        priya.Row.Duration.ShouldBeNull();
        priya.Row.Price.ShouldBeNull();
    }

    [Fact]
    public async Task Who_offers_a_service_differs_by_service_so_the_who_with_picker_does_too()
    {
        (await SeedAsync()).ShouldBeTrue();
        var tenantId = await TenantIdAsync();
        await using var scope = factory.CreateTenantScope(tenantId);
        var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
        var resolver = scope.ServiceProvider.GetRequiredService<IServiceOfferingResolver>();
        var staff = await db.StaffMembers.AsNoTracking().ToDictionaryAsync(s => s.Id, s => s.DisplayName);
        var services = await db.Services.AsNoTracking().ToDictionaryAsync(s => s.Name, s => s.Id);

        async Task<string[]> WhoOffersAsync(string service)
            => (await resolver.ResolveAsync(services[service], staff.Keys.ToList())).Values
                .Where(o => o.Offers)
                .Select(o => staff[o.StaffMemberId])
                .Order(StringComparer.Ordinal)
                .ToArray();

        (await WhoOffersAsync("HAIR MEN 17: Haircut Scissors")).ShouldBe(["Anna Kowalska", "Ella Morgan", "Marek Nowicki", "Tom Reed"]);
        (await WhoOffersAsync("HAIR MEN 20: Colour" + ServiceRules.VariantSeparator + "Option 1")).ShouldBe(["Anna Kowalska", "Marek Nowicki", "Priya Shah", "Tom Reed"], "the junior stylist does no colour");
        (await WhoOffersAsync("HAIR WOMEN 07: Cut, Wash & Blow Dry" + ServiceRules.VariantSeparator + "Option 1")).ShouldBe(["Anna Kowalska", "Ella Morgan", "Priya Shah", "Tom Reed"]);
        (await WhoOffersAsync("BROWS04: Brows Lamination")).ShouldBe(["Anna Kowalska", "Grace Okafor", "Priya Shah", "Tom Reed"]);
        (await WhoOffersAsync("BEAUTY02: Manicure")).ShouldBe(["Anna Kowalska", "Priya Shah", "Tom Reed"], "none of the three newer people does nails");
    }

    [Fact]
    public async Task An_existing_demo_salon_without_overrides_receives_them_once()
    {
        await SeedAsync();
        var tenantId = await TenantIdAsync();
        await using (var scope = factory.CreateTenantScope(tenantId))
        {
            var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
            db.StaffServiceOverrides.RemoveRange(await db.StaffServiceOverrides.ToListAsync());
            await db.SaveChangesAsync();
        }

        (await SeedAsync()).ShouldBeFalse("the tenant already existed");
        (await OverridesAsync(tenantId)).Count.ShouldBe(AllOverrides);

        (await SeedAsync()).ShouldBeFalse();
        (await OverridesAsync(tenantId)).Count.ShouldBe(AllOverrides, "seeding again adds nothing");
    }

    [Fact]
    public async Task A_salon_that_already_has_any_override_is_left_alone()
    {
        await SeedAsync();
        var tenantId = await TenantIdAsync();
        Guid keptId;
        await using (var scope = factory.CreateTenantScope(tenantId))
        {
            var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
            var rows = await db.StaffServiceOverrides.ToListAsync();
            var kept = rows.Single(o => o.Offers);
            db.StaffServiceOverrides.RemoveRange(rows.Where(o => o.Id != kept.Id));
            kept.Price = 70m;
            keptId = kept.Id;
            await db.SaveChangesAsync();
        }

        (await SeedAsync()).ShouldBeFalse();

        var remaining = (await OverridesAsync(tenantId)).ShouldHaveSingleItem();
        remaining.Row.Id.ShouldBe(keptId);
        remaining.Row.Price.ShouldBe(70m);
    }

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

    private async Task<List<(StaffServiceOverride Row, string Staff, string Service)>> OverridesAsync(Guid tenantId)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
        var rows = await db.StaffServiceOverrides.AsNoTracking().ToListAsync();
        var staff = await db.StaffMembers.AsNoTracking().ToDictionaryAsync(s => s.Id, s => s.DisplayName);
        var services = await db.Services.AsNoTracking().ToDictionaryAsync(s => s.Id, s => s.Name);
        return rows.Select(r => (r, staff[r.StaffMemberId], services[r.ServiceId])).ToList();
    }
}