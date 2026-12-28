using NodaTime;
using Salon.Services.Identity;

namespace Salon.Services.ClientPortal;

/// <summary>The numbers of a client's password (ADR 0159): those of the salon's own logins.</summary>
public static class ClientPasswordRules
{
    public const int MinLength = IUserService.MinPasswordLength;

    /// <summary>A longer one is refused before it is hashed.</summary>
    public const int MaxLength = 128;

    /// <summary>How long after the right code a password may be chosen: time for a short form, not to come back tomorrow.</summary>
    public static Duration ProofLifetime { get; } = Duration.FromMinutes(30);
}
