using Microsoft.EntityFrameworkCore;
using Salon.Data;

namespace Salon.Services.Appointments;

internal static class VisitLock
{
    /// <summary>
    /// Holds the visit's row until the transaction ends (ADR 0061), so two requests that act on the same visit and its
    /// money go one after the other and the second sees what the first wrote. A write that changes nothing: the row lock
    /// is the point. Returns 0 when the salon has no such visit.
    /// </summary>
    public static Task<int> LockVisitAsync(this SalonDbContext db, Guid appointmentId, CancellationToken cancellationToken)
        => db.Appointments.Where(a => a.Id == appointmentId).ExecuteUpdateAsync(s => s.SetProperty(a => a.DurationMinutes, a => a.DurationMinutes), cancellationToken);
}