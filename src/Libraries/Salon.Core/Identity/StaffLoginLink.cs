using NodaTime;
using Salon.Core.Domain;
using Salon.Core.Tenancy;

namespace Salon.Core.Identity;

/// <summary>
/// A one-time link to a staff login, sent by email (ADR 0145): "Forgot password?", or an
/// invitation to a login never used (ADR 0148). Only the hash of its secret is kept, so a copy of the table opens
/// nothing. It works once, until <see cref="ExpiresAt"/>, and a newer link of the same purpose takes it back.
/// </summary>
public class StaffLoginLink : BaseEntity, ITenantEntity
{
    /// <summary>SHA-256 as lower-case hex.</summary>
    public const int TokenHashLength = 64;

    public Guid TenantId { get; set; }

    /// <summary>The login the link sets a password for.</summary>
    public Guid UserId { get; set; }

    /// <summary><see cref="StaffLoginLinkRules.Hash"/> of the secret; the secret itself is only ever in the email.</summary>
    public required string TokenHash { get; set; }

    public StaffLoginLinkPurpose Purpose { get; set; }

    public Instant CreatedAt { get; set; }

    public Instant ExpiresAt { get; set; }

    /// <summary>When the link set a password or was taken back (a newer link, a password set another way, a login turned off); null while it can still be used.</summary>
    public Instant? UsedAt { get; set; }
}

public enum StaffLoginLinkPurpose
{
    /// <summary>"Forgot password?": an hour, once.</summary>
    Reset = 1,

    /// <summary>An owner invited the person to choose their first password (ADR 0148): seven days, once.</summary>
    Invitation = 2,
}