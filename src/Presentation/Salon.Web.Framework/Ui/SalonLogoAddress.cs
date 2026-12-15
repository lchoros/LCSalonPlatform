using Salon.Services.Settings;

namespace Salon.Web.Framework.Ui;

/// <summary>
/// Where the salon's logo is fetched from (ADR 0132). The ShowSalonLogo slice owns the route; it is named here so the
/// header of every public page and the owner's form can write the address without referencing that slice. The path
/// itself is <see cref="SalonLogoPaths"/>'s, which the emails to clients also use.
/// </summary>
public static class SalonLogoAddress
{
    /// <summary>The route template of the logo, on the salon's own host.</summary>
    public const string Route = SalonLogoPaths.Folder + "/{logoId:guid}";

    /// <summary>The query value that names the version; a browser keeps what it fetched under one version for good.</summary>
    public const string VersionParameter = PictureCaching.VersionParameter;

    /// <summary>The address of the logo in that version.</summary>
    public static string For(Guid logoId, string version) => SalonLogoPaths.For(logoId, version);

    /// <summary>How long a browser may keep what the address gave it (the rule of <see cref="PictureCaching"/>). A logo is always for visitors.</summary>
    public static string CacheControlFor(bool isCurrentVersion, bool signedIn)
        => PictureCaching.CacheControlFor(shownToVisitors: true, isCurrentVersion, signedIn);
}