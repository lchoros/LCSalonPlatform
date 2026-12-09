using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using NodaTime;

namespace Salon.Core.Clients;

/// <summary>
/// The rules of a personal link (ADR 0113). The secret is 32 random bytes from the system's cryptographic generator,
/// written base64url (43 characters); only its SHA-256 is stored, and a link is found by that hash, so nothing is ever
/// compared character by character and a copy of the table opens nothing. A link lives ninety days from its last use.
/// </summary>
public static class ClientAccessLinkRules
{
    public const int TokenBytes = 32;

    /// <summary>Length of the base64url text of <see cref="TokenBytes"/> bytes, without padding.</summary>
    public const int TokenLength = 43;

    /// <summary>Links a client may ask for by email in <see cref="AskedWindow"/>; more are not sent, and the page says the same.</summary>
    public const int MaxAskedPerWindow = 3;

    /// <summary>
    /// How long a link opens the pages after it was made or last used. A named constant and not a salon's setting: it
    /// is a security property of the platform. A salon sees its clients every four to eight weeks, so a client who
    /// keeps coming keeps a link that works.
    /// </summary>
    public static Duration Lifetime { get; } = Duration.FromDays(90);

    public static Duration AskedWindow { get; } = Duration.FromHours(1);

    public static string GenerateToken() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(TokenBytes));

    /// <summary>The stored form of a secret: SHA-256 as lower-case hex. A secret this long needs no salt or stretching.</summary>
    public static string Hash(string token)
    {
        ArgumentNullException.ThrowIfNull(token);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(token)));
    }

    /// <summary>True for text of the right length and alphabet; a cheap guard before the database is asked.</summary>
    public static bool LooksValid(string? token)
        => token is { Length: TokenLength } && token.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    /// <summary>A new link for the card, alive for <see cref="Lifetime"/> from <paramref name="now"/>.</summary>
    public static ClientAccessLink New(Guid tenantId, Guid clientId, string tokenHash, ClientAccessLinkKind kind, Instant now)
        => new()
        {
            TenantId = tenantId,
            ClientId = clientId,
            TokenHash = tokenHash,
            Kind = kind,
            CreatedAt = now,
            ExpiresAt = now + Lifetime,
        };

    /// <summary>Whether the link opens the pages at <paramref name="now"/>: not taken back and not past its date.</summary>
    public static bool Opens(ClientAccessLink link, Instant now)
    {
        ArgumentNullException.ThrowIfNull(link);
        return link.RevokedAt is null && now < link.ExpiresAt;
    }

    /// <summary>Stamps a use: the ninety days start again from <paramref name="now"/>.</summary>
    public static void Use(ClientAccessLink link, Instant now)
    {
        ArgumentNullException.ThrowIfNull(link);
        link.LastUsedAt = now;
        link.ExpiresAt = now + Lifetime;
    }

    /// <summary>
    /// What happens to a request for the link. Only <see cref="LinkDelivery.Sent"/> sends anything; whatever the
    /// outcome, the page answers the same, so the outcome is for the log line alone.
    /// </summary>
    /// <param name="canSignIn">The card is one a session can hang on: a number on it, not erased or merged away (ADR 0083).</param>
    /// <param name="askedLately">Links the client asked for in the last <see cref="AskedWindow"/>.</param>
    public static LinkDelivery Delivery(bool found, bool hasEmail, bool canSignIn, bool emailsOn, int askedLately)
    {
        if (!found)
        {
            return LinkDelivery.NotFound;
        }

        if (!hasEmail)
        {
            return LinkDelivery.NoEmail;
        }

        if (!canSignIn)
        {
            return LinkDelivery.CannotSignIn;
        }

        if (!emailsOn)
        {
            return LinkDelivery.EmailsOff;
        }

        return askedLately >= MaxAskedPerWindow ? LinkDelivery.TooManyRequests : LinkDelivery.Sent;
    }
}

/// <summary>What became of a request for the link; logged, never shown.</summary>
public enum LinkDelivery
{
    Sent = 1,
    NotFound = 2,
    NoEmail = 3,
    CannotSignIn = 4,
    EmailsOff = 5,
    TooManyRequests = 6,
}