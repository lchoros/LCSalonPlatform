using NodaTime;
using Salon.Core.Domain;
using Salon.Core.Tenancy;

namespace Salon.Core.Clients;

/// <summary>
/// The password a client signs in with (ADR 0159), one row for each card that has one. It has a table of its own so the
/// hash never travels with the card into a list, an export or a log. The client signs in with the address on their card:
/// when that address changes, the row goes.
/// </summary>
public class ClientLogin : BaseEntity, ITenantEntity
{
    public const int PasswordHashMaxLength = 500;

    public Guid TenantId { get; set; }

    /// <summary>The card the password opens.</summary>
    public Guid ClientId { get; set; }

    /// <summary>Made by the same hasher as the salon's own logins; the password itself is never stored.</summary>
    public required string PasswordHash { get; set; }

    /// <summary>Tries since the last right password or the last lock.</summary>
    public int FailedCount { get; set; }

    /// <summary>No password is accepted before this moment; null when there was no lock.</summary>
    public Instant? LockedOutUntil { get; set; }

    public Instant CreatedAt { get; set; }

    /// <summary>When the password was last set.</summary>
    public Instant UpdatedAt { get; set; }

    /// <summary>Keeps the hash out of any log line that prints the row.</summary>
    public override string ToString() => $"{nameof(ClientLogin)} {{ ClientId = {ClientId} }}";
}
