namespace Salon.Web.Framework.Ui;

/// <summary>
/// Where a photo of the salon is fetched from (ADR 0117). The ShowSalonPhoto slice owns the route; it is named here so
/// the "About us" page and the owner's form can write the address without referencing that slice.
/// </summary>
public static class SalonPhotoAddress
{
    /// <summary>The route template of the photo, on the salon's own host.</summary>
    public const string Route = Folder + "/{photoId:guid}";

    private const string Folder = "salon-photo";

    /// <summary>The query value that names the version; a browser keeps what it fetched under one version for good.</summary>
    public const string VersionParameter = PictureCaching.VersionParameter;

    /// <summary>The address of the photo in that version.</summary>
    public static string For(Guid photoId, string version)
        => $"/{Folder}/{photoId}?{VersionParameter}={Uri.EscapeDataString(version)}";

    /// <summary>
    /// How long a browser may keep what the address gave it (the rule of <see cref="PictureCaching"/>). A photo of the
    /// salon is always for visitors: while it exists, it is on the page.
    /// </summary>
    public static string CacheControlFor(bool isCurrentVersion, bool signedIn)
        => PictureCaching.CacheControlFor(shownToVisitors: true, isCurrentVersion, signedIn);
}
