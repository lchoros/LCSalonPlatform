namespace Salon.Web.Framework.Ui;

/// <summary>
/// How long a browser may keep a picture a salon uploaded (ADR 0088, ADR 0100): a staff member's face and a service's
/// picture follow the same rule, because both are addressed by a version that changes when the picture does.
/// </summary>
public static class PictureCaching
{
    /// <summary>The query value that names the version; a browser keeps what it fetched under one version for good.</summary>
    public const string VersionParameter = "v";

    /// <summary>
    /// Asked with the current version, the picture is kept for a year and never asked for again, because the address
    /// changes when the picture does; without it the browser must ask before using its copy. A signed-in user's copy
    /// stays in their own browser: an answer to a request that carried the sign-in cookie can carry a renewed one,
    /// which a cache others share must never keep. A picture visitors may not see (a person who no longer works here,
    /// a service no longer offered) is shown to signed-in users only, and asked for each time.
    /// </summary>
    public static string CacheControlFor(bool shownToVisitors, bool isCurrentVersion, bool signedIn)
    {
        if (!shownToVisitors)
        {
            return "private, no-cache";
        }

        if (!isCurrentVersion)
        {
            return signedIn ? "private, no-cache" : "no-cache";
        }

        return signedIn ? "private, max-age=31536000, immutable" : "public, max-age=31536000, immutable";
    }
}