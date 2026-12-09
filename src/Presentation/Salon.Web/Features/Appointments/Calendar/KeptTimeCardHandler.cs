using Microsoft.EntityFrameworkCore;
using NodaTime;
using Salon.Core.Cqrs;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Services.Appointments;
using Salon.Services.Tenancy;

namespace Salon.Web.Features.Appointments.Calendar;

/// <summary>
/// Reads through the tenant filter only: the kept time from <see cref="IWaitlistOfferService"/>, which owns what "kept"
/// means, then the client's name (never health notes, ADR 0011), the service and the person, in the salon's zone.
/// </summary>
public sealed class KeptTimeCardHandler(
    SalonDbContext db,
    ITenantContext tenantContext,
    ITenantLookup tenantLookup,
    IWaitlistOfferService waitlistOffers,
    IClock clock) : IRequestHandler<KeptTimeCardQuery, KeptTimeCard?>
{
    public async Task<KeptTimeCard?> HandleAsync(KeptTimeCardQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var now = clock.GetCurrentInstant();
        var kept = await waitlistOffers.FindKeptAsync(request.OfferId, now, cancellationToken);
        if (kept is null)
        {
            return null;
        }

        // The tenant guard has already refused tenant-less requests; this only narrows the type.
        var tenantId = tenantContext.TenantId ?? throw new TenantViolationException($"{nameof(KeptTimeCardQuery)} requires a tenant in scope.");
        var tenant = await tenantLookup.FindByIdAsync(tenantId, cancellationToken)
            ?? throw new InvalidOperationException($"Tenant {tenantId} is in scope but has no row.");
        var zone = DateTimeZoneProviders.Tzdb[tenant.TimeZoneId];

        var clientName = await db.Clients.AsNoTracking()
            .Where(c => c.Id == kept.ClientId)
            .Select(c => c.FirstName + " " + c.LastName)
            .FirstOrDefaultAsync(cancellationToken) ?? string.Empty;
        var serviceName = await db.Services.AsNoTracking()
            .Where(s => s.Id == kept.ServiceId)
            .Select(s => s.Name)
            .FirstOrDefaultAsync(cancellationToken) ?? string.Empty;
        var staffName = await db.StaffMembers.AsNoTracking()
            .Where(s => s.Id == kept.StaffMemberId)
            .Select(s => s.DisplayName)
            .FirstOrDefaultAsync(cancellationToken) ?? string.Empty;

        var start = kept.Start.InZone(zone);
        var heldUntil = kept.HeldUntil.InZone(zone).LocalDateTime;
        return new KeptTimeCard(
            kept.OfferId,
            start.Date,
            start.TimeOfDay,
            kept.End.InZone(zone).TimeOfDay,
            heldUntil,
            heldUntil.Date == now.InZone(zone).Date,
            clientName,
            serviceName,
            staffName);
    }
}