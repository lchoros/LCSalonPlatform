namespace Salon.Services.Settings;

/// <summary>
/// Where the salon's logo is fetched from on its own host (ADR 0132), for the messages that leave the request: an email
/// to a client carries it as an absolute address built by <c>IPublicUrlBuilder</c>. The ShowSalonLogo slice owns the
/// route; the web layer's <c>SalonLogoAddress</c> writes the same path from here, so the two cannot drift.
/// </summary>
public static class SalonLogoPaths
{
    /// <summary>The first segment of the logo's path.</summary>
    public const string Folder = "salon-logo";

    /// <summary>The query value that names the version, as for every picture a salon uploads.</summary>
    public const string VersionParameter = "v";

    /// <summary>The path and query of the logo in that version: <c>/salon-logo/{id}?v={version}</c>.</summary>
    public static string For(Guid logoId, string version)
        => $"/{Folder}/{logoId}?{VersionParameter}={Uri.EscapeDataString(version)}";
}