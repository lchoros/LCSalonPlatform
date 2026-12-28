using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Salon.Data;

namespace Salon.Tests.Integration.Infrastructure;

/// <summary>Time passing for codes already sent (ADR 0166), without waiting for it.</summary>
internal static class CodesInTheDatabase
{
    public static async Task LetTimePassAsync(this SalonWebApplicationFactory factory, Guid tenantId, Duration passed)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        foreach (var row in await scope.ServiceProvider.GetRequiredService<SalonDbContext>().PhoneVerifications.ToListAsync())
        {
            row.CreatedAt -= passed;
            row.ExpiresAt -= passed;
        }

        await scope.ServiceProvider.GetRequiredService<SalonDbContext>().SaveChangesAsync();
    }
}