namespace Salon.Web.Framework.Ui;

/// <summary>
/// Where a service's picture is fetched from (ADR 0100). The ShowServicePhoto slice owns the route; it is named here
/// so the slices that show the picture (the public list of services, the admin list) can write its address without
/// referencing that slice.
/// </summary>
public static class ServicePhotoAddress
{
    /// <summary>The route template of the picture, on the salon's own host.</summary>
    public const string Route = Folder + "/{serviceId:guid}";

    private const string Folder = "service-photo";

    /// <summary>The query value that names the version; a browser keeps what it fetched under one version for good.</summary>
    public const string VersionParameter = PictureCaching.VersionParameter;

    /// <summary>The address of the service's picture in that version, or null when it has none (a letter is shown instead).</summary>
    public static string? For(Guid serviceId, string? version)
        => string.IsNullOrEmpty(version) ? null : $"/{Folder}/{serviceId}?{VersionParameter}={Uri.EscapeDataString(version)}";

    /// <summary>The address of the service's picture when the list of versions has one for it, else null.</summary>
    public static string? For(Guid serviceId, IReadOnlyDictionary<Guid, string> versions)
    {
        ArgumentNullException.ThrowIfNull(versions);
        return versions.TryGetValue(serviceId, out var version) ? For(serviceId, version) : null;
    }

    /// <summary>
    /// How long a browser may keep what the address gave it (the rule of <see cref="PictureCaching"/>). A service the
    /// salon no longer offers is shown to signed-in users only, and asked for each time.
    /// </summary>
    public static string CacheControlFor(bool serviceIsActive, bool isCurrentVersion, bool signedIn)
        => PictureCaching.CacheControlFor(serviceIsActive, isCurrentVersion, signedIn);
}