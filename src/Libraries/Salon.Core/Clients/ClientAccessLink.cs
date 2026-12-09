using NodaTime;
using Salon.Core.Domain;
using Salon.Core.Tenancy;

namespace Salon.Core.Clients;

/// <summary>
/// A personal link to a client's own pages, "My bookings" (ADR 0113): whoever opens it is signed in as that client
/// with the session of ADR 0083. Only the hash of its secret is kept, so the link can be recognised but never written
/// out again: every message that carries one gets a new one. It lives <see cref="ClientAccessLinkRules.Lifetime"/>
/// from its last use, and goes when the client signs out, when the email address on the card changes, and with the
/// card when the client is forgotten.
/// </summary>
public class ClientAccessLink : BaseEntity, ITenantEntity
{
    /// <summary>SHA-256 as lower-case hex.</summary>
    public const int TokenHashLength = 64;

    public Guid TenantId { get; set; }

    /// <summary>The card the link signs in as.</summary>
    public Guid ClientId { get; set; }

    /// <summary><see cref="ClientAccessLinkRules.Hash"/> of the secret; the secret itself is only ever in the message.</summary>
    public required string TokenHash { get; set; }

    /// <summary>Sent inside a message about a visit, or asked for on the page.</summary>
    public ClientAccessLinkKind Kind { get; set; }

    public Instant CreatedAt { get; set; }

    /// <summary>When the link last opened the pages; null until it is first used.</summary>
    public Instant? LastUsedAt { get; set; }

    /// <summary>The link opens nothing from this moment; each use moves it to <see cref="ClientAccessLinkRules.Lifetime"/> later.</summary>
    public Instant ExpiresAt { get; set; }

    /// <summary>Taken back (the client signed out, the card's email changed); null while it stands.</summary>
    public Instant? RevokedAt { get; set; }
}

public enum ClientAccessLinkKind
{
    /// <summary>Put into a confirmation, reminder, new-time or cancellation message by its tag.</summary>
    InMessage = 1,

    /// <summary>Emailed because the client asked for it on "My bookings"; these are what the hourly limit counts.</summary>
    Asked = 2,
}