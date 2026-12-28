using Microsoft.EntityFrameworkCore;
using NodaTime;
using Salon.Core.Cqrs;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Services.Appointments;
using Salon.Services.Tenancy;

namespace Salon.Web.Features.Appointments.UndoNoShow;

/// <summary>Runs inside the pipeline's transaction (ADR 0003): the status, its history row, the event and a waiver commit together.</summary>
public sealed class UndoNoShowHandler(
    SalonDbContext db,
    INoShowService noShows,
    IBookingService booking,
    ITenantContext tenantContext,
    ITenantLookup tenantLookup) : IRequestHandler<UndoNoShowCommand, UndoNoShowResult>
{
    public async Task<UndoNoShowResult> HandleAsync(UndoNoShowCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var undone = await noShows.UndoAsync(request.AppointmentId, request.ByUserId, cancellationToken);
        var zone = await SalonZone.OfAsync(tenantContext, tenantLookup, cancellationToken);
        UndoNoShowOverlap? also = null;
        if (await booking.FindClientOverlapAsync(request.AppointmentId, cancellationToken) is { } overlap)
        {
            var clientName = await db.Clients.AsNoTracking()
                .Where(c => c.Id == undone.Visit.ClientId)
                .Select(c => c.FirstName + " " + c.LastName)
                .FirstOrDefaultAsync(cancellationToken) ?? string.Empty;
            also = new UndoNoShowOverlap(clientName, overlap.ServiceName, overlap.StaffName, overlap.Start.InZone(zone).TimeOfDay);
        }

        return new UndoNoShowResult(undone.Visit.Start.InZone(zone).Date, undone.Status, undone.FeeWaived is not null, also);
    }
}

public sealed class VisitDayHandler(SalonDbContext db, ITenantContext tenantContext, ITenantLookup tenantLookup) : IRequestHandler<VisitDayQuery, LocalDate?>
{
    public async Task<LocalDate?> HandleAsync(VisitDayQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var start = await db.Appointments.AsNoTracking()
            .Where(a => a.Id == request.AppointmentId)
            .Select(a => (Instant?)a.Start)
            .FirstOrDefaultAsync(cancellationToken);
        var zone = await SalonZone.OfAsync(tenantContext, tenantLookup, cancellationToken);
        return start?.InZone(zone).Date;
    }
}

internal static class SalonZone
{
    /// <summary>The salon's own zone. The tenant guard has already refused tenant-less requests; this only narrows the type.</summary>
    public static async Task<DateTimeZone> OfAsync(ITenantContext tenantContext, ITenantLookup tenantLookup, CancellationToken cancellationToken)
    {
        var tenantId = tenantContext.TenantId ?? throw new TenantViolationException("A no-show belongs to a salon; a tenant must be in scope.");
        var tenant = await tenantLookup.FindByIdAsync(tenantId, cancellationToken)
            ?? throw new InvalidOperationException($"Tenant {tenantId} is in scope but has no row.");
        return DateTimeZoneProviders.Tzdb[tenant.TimeZoneId];
    }
}