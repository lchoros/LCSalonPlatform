using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NodaTime;
using Salon.Core.Tasks;
using Salon.Data;
using Salon.Services.Tenancy;

namespace Salon.Services.ClientPortal;

/// <summary>
/// Daily tidy-up of ADR 0113: deletes the personal links that can no longer open anything (past their date, or taken
/// back) in every active tenant, each inside its own tenant scope so the filter and row-level security apply. Every
/// message makes a new link, so without this the table would only grow.
/// </summary>
internal sealed class ClientAccessLinkCleanupTask(ITenantScopeRunner tenants, IClock clock, ILogger<ClientAccessLinkCleanupTask> logger) : IScheduleTask
{
    public const string Name = "ClientPortal.CleanupLinks";

    public string SystemName => Name;

    public string CronExpression => "40 3 * * *";

    public Task ExecuteAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetCurrentInstant();
        return tenants.ForEachTenantAsync(async (services, tenant, ct) =>
        {
            var deleted = await services.GetRequiredService<SalonDbContext>().ClientAccessLinks
                .Where(l => l.ExpiresAt <= now || l.RevokedAt != null)
                .ExecuteDeleteAsync(ct)
                .ConfigureAwait(false);
            if (deleted > 0)
            {
                logger.LogInformation("Deleted {Count} personal links that no longer open anything for tenant {Slug}", deleted, tenant.Slug);
            }
        }, cancellationToken);
    }
}