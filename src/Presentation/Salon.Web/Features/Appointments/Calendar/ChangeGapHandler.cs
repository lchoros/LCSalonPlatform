using Microsoft.EntityFrameworkCore;
using NodaTime;
using Salon.Core.Cqrs;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Services.Appointments;
using Salon.Services.Tenancy;

namespace Salon.Web.Features.Appointments.Calendar;

/// <summary>
/// Runs inside the pipeline's transaction (ADR 0003). The booking service's exceptions (not found, not active, no gap,
/// not free) go through for the controller to turn into a 404 or a message, as for a move.
/// </summary>
public sealed class ChangeGapHandler(
    SalonDbContext db,
    IBookingService booking,
    ITenantContext tenantContext,
    ITenantLookup tenantLookup) : IRequestHandler<ChangeGapCommand, ChangeGapResult>
{
    public async Task<ChangeGapResult> HandleAsync(ChangeGapCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        // The validator has already refused a length the card does not offer; the tenant guard, tenant-less requests.
        var tenantId = tenantContext.TenantId ?? throw new TenantViolationException($"{nameof(ChangeGapCommand)} requires a tenant in scope.");
        var tenant = await tenantLookup.FindByIdAsync(tenantId, cancellationToken)
            ?? throw new InvalidOperationException($"Tenant {tenantId} is in scope but has no row.");
        var zone = DateTimeZoneProviders.Tzdb[tenant.TimeZoneId];

        var appointment = await booking.ChangeGapAsync(request.AppointmentId, request.Minutes!.Value, request.ByUserId, cancellationToken);

        var clientName = await db.Clients.AsNoTracking()
            .Where(c => c.Id == appointment.ClientId)
            .Select(c => c.FirstName + " " + c.LastName)
            .FirstOrDefaultAsync(cancellationToken) ?? string.Empty;
        var end = appointment.End.InZone(zone);
        return new ChangeGapResult(appointment.Id, appointment.StaffMemberId, clientName, appointment.Start.InZone(zone).Date, request.Minutes.Value, end.TimeOfDay);
    }
}