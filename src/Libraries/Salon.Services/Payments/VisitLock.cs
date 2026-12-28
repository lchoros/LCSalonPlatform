using Microsoft.EntityFrameworkCore;
using Salon.Data;

namespace Salon.Services.Payments;

/// <summary>
/// The one lock on a visit's bill (ADR 0061, ADR 0156). Whoever writes money, a gift voucher, a deposit, its return
/// or a product against a visit takes it first, before any other row (a voucher, a product), and reads the bill only
/// after: so two requests go one after the other, the second sees what the first wrote, and neither can hold what the
/// other waits for.
/// </summary>
internal static class VisitLock
{
    /// <summary>
    /// Holds the visit's row until the transaction ends; the caller must be in one. A write that changes nothing: the
    /// row lock is the point. Returns how many rows it found (none: the salon has no such visit).
    /// </summary>
    public static Task<int> HoldAsync(SalonDbContext db, Guid appointmentId, CancellationToken cancellationToken)
        => db.Appointments.Where(a => a.Id == appointmentId).ExecuteUpdateAsync(s => s.SetProperty(a => a.DurationMinutes, a => a.DurationMinutes), cancellationToken);
}