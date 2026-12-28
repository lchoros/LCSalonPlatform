namespace Salon.Web.Framework.ClientPortal;

/// <summary>
/// The app as Google knows it (ADR 0163), section "Google". One client for every salon. The secret lives only in the
/// server's own settings or the developer's user secrets, never in the repository. While one of the two is missing
/// "Continue with Google" is not offered, whatever the flag says.
/// </summary>
public sealed class GoogleOptions
{
    public const string SectionName = "Google";

    /// <summary>"….apps.googleusercontent.com". Not a secret: it is part of the address the browser is sent to.</summary>
    public string ClientId { get; set; } = string.Empty;

    /// <summary>Sent to Google's token address only. Never logged.</summary>
    public string ClientSecret { get; set; } = string.Empty;

    /// <summary>
    /// The one address Google sends every client back to, exactly as it is registered there. Null means
    /// <see cref="ClientPortalDefaults.GoogleCallbackPath"/> on the platform's own host.
    /// </summary>
    public Uri? CallbackUrl { get; set; }

    public bool IsComplete => !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ClientSecret);
}