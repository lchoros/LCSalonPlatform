using Microsoft.EntityFrameworkCore;
using Salon.Data;

namespace Salon.Services.Appointments;

/// <summary>
/// The one lock on a visit (ADR 0061, ADR 0156, ADR 0165). Whoever changes its status or its time, or writes money, a
/// gift voucher, a deposit, its return or a product against it, takes it first, before any other row (a voucher, a product), and reads the visit and its
/// bill only after: so two requests go one after the other, the second sees what the first wrote, and neither can hold what the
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

    /// <summary>
    /// Runs <paramref name="work"/> in the caller's transaction, or in its own when the caller has none, so a lock taken
    /// inside holds until what it guards is written.
    /// </summary>
    public static async Task<T> InTransactionAsync<T>(SalonDbContext db, Func<Task<T>> work, CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction is not null)
        {
            return await work().ConfigureAwait(false);
        }

        var own = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using (own.ConfigureAwait(false))
        {
            var result = await work().ConfigureAwait(false);
            await own.CommitAsync(cancellationToken).ConfigureAwait(false);
            return result;
        }
    }
}