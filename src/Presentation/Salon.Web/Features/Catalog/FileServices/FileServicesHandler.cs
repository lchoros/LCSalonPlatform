using Microsoft.EntityFrameworkCore;
using Salon.Core.Catalog.Events;
using Salon.Core.Cqrs;
using Salon.Core.Events;
using Salon.Core.Tenancy;
using Salon.Data;

namespace Salon.Web.Features.Catalog.FileServices;

/// <summary>
/// Runs inside the pipeline's transaction (ADR 0003) after <see cref="FileServicesValidator"/>: the moved rows and
/// their outbox rows (ADR 0007) commit together or not at all. Only a service whose answer differs from where it sits
/// is changed, and only its category; each one publishes <see cref="ServiceUpdated"/> like an edit of the service
/// does. Through the tenant filter, so a row of another salon is never read, let alone moved.
/// </summary>
public sealed class FileServicesHandler(SalonDbContext db, ITenantContext tenantContext, IEventPublisher publisher) : IRequestHandler<FileServicesCommand, int>
{
    public async Task<int> HandleAsync(FileServicesCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        // The tenant guard has already refused tenant-less requests; this only narrows the type.
        var tenantId = tenantContext.TenantId ?? throw new TenantViolationException($"{nameof(FileServicesCommand)} requires a tenant in scope.");

        var ids = request.Answers.Select(a => a.ServiceId).ToList();
        var services = await db.Services.Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, cancellationToken);
        var moved = new List<Guid>();
        foreach (var answer in request.Answers)
        {
            if (services.TryGetValue(answer.ServiceId, out var service) && service.CategoryId != answer.CategoryId)
            {
                service.CategoryId = answer.CategoryId;
                moved.Add(service.Id);
            }
        }

        if (moved.Count == 0)
        {
            return 0;
        }

        await db.SaveChangesAsync(cancellationToken);
        foreach (var serviceId in moved)
        {
            await publisher.PublishAsync(new ServiceUpdated(serviceId, tenantId), cancellationToken);
        }

        return moved.Count;
    }
}