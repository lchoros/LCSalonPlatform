using Salon.Data;

namespace Salon.Services.Events;

/// <summary>How the outbox stands, for the operator's jobs dashboard (ADR 0143).</summary>
public interface IOutboxStatus
{
    /// <summary>
    /// Counts the outbox's unfinished messages. Synchronous because Hangfire's dashboard asks for its numbers while it
    /// renders; three counts on an indexed table, on a page only the operator opens.
    /// </summary>
    OutboxCounts Count();
}

/// <param name="Waiting">Not tried yet: the next minute's run picks them up.</param>
/// <param name="Retrying">Failed at least once and booked for another try (ADR 0007's backoff).</param>
/// <param name="GivenUp">Failed on their last try (<c>Outbox:MaxAttempts</c>): nobody will send them now.</param>
public sealed record OutboxCounts(int Waiting, int Retrying, int GivenUp);

internal sealed class OutboxStatus(SalonDbContext db) : IOutboxStatus
{
    public OutboxCounts Count()
    {
        // The outbox belongs to no salon (it has no tenant filter): these are the platform's numbers.
        var open = db.OutboxMessages.Where(m => m.ProcessedAt == null);
        return new OutboxCounts(
            open.Count(m => m.FailedAt == null && m.Attempts == 0),
            open.Count(m => m.FailedAt == null && m.Attempts > 0),
            open.Count(m => m.FailedAt != null));
    }
}