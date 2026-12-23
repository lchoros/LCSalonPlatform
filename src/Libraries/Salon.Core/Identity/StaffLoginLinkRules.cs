using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using NodaTime;

namespace Salon.Core.Identity;

/// <summary>
/// The rules of a staff login link (ADR 0145), the shape of a client's personal link (ADR 0113) with a far shorter life:
/// 32 random bytes from the system's cryptographic generator written base64url (43 characters), stored only as SHA-256,
/// found by that hash. Named constants, not a salon's settings: they are security properties of the platform.
/// </summary>
public static class StaffLoginLinkRules
{
    public const int TokenBytes = 32;

    /// <summary>Length of the base64url text of <see cref="TokenBytes"/> bytes, without padding.</summary>
    public const int TokenLength = 43;

    /// <summary>Reset links a login may be sent in <see cref="ResetWindow"/>; more asks get the same answer and nothing.</summary>
    public const int MaxResetsPerWindow = 3;

    /// <summary>How long a reset link works: long enough to find the email, short enough that an old inbox is no key.</summary>
    public static Duration ResetLifetime { get; } = Duration.FromHours(1);

    public static Duration ResetWindow { get; } = Duration.FromHours(1);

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

    public static StaffLoginLink NewReset(Guid tenantId, Guid userId, string tokenHash, Instant now) => new()
    {
        TenantId = tenantId,
        UserId = userId,
        TokenHash = tokenHash,
        Purpose = StaffLoginLinkPurpose.Reset,
        CreatedAt = now,
        ExpiresAt = now + ResetLifetime,
    };

    /// <summary>Not used, not taken back, not expired.</summary>
    public static bool Works(StaffLoginLink link, Instant now)
    {
        ArgumentNullException.ThrowIfNull(link);
        return link.UsedAt is null && now < link.ExpiresAt;
    }
}