using Microsoft.AspNetCore.Mvc;
using Salon.Core.Pictures;
using Salon.Core.Settings;
using Salon.Core.Tenancy;
using Salon.Services.Settings;
using Salon.Services.Tenancy;
using Salon.Web.Framework.Ui;

namespace Salon.Web.Components;

/// <summary>
/// The salon's own logo on the owner's Look tab (ADR 0132): the current logo as clients see it, with the salon's name as
/// its alt text, a form to upload one, the limits said before a file is picked, and a "Remove logo" that asks first. A
/// view component, not a slice: the page belongs to the ButtonColour slice and the posts to the SalonLogo slice, and
/// neither may reference the other. It also shows what the last post left behind.
/// </summary>
public sealed class SalonLogoFormViewComponent(ISalonLogoService logos, ITenantContext tenantContext, ITenantLookup tenants) : ViewComponent
{
    public async Task<IViewComponentResult> InvokeAsync()
    {
        var logo = await logos.CurrentAsync(HttpContext.RequestAborted);
        var name = tenantContext.TenantId is { } tenantId ? (await tenants.FindByIdAsync(tenantId, HttpContext.RequestAborted))?.Name : null;
        return View(new SalonLogoFormModel(
            name ?? string.Empty,
            logo is null ? null : SalonLogoPicture.Of(logo),
            string.Join(',', PictureRules.ContentTypes),
            TempData[SalonLogoForm.FlashKey] as string,
            TempData[SalonLogoForm.ProblemKey] as string));
    }
}

/// <summary>The logo as an image: its address and the box it is shown in (<see cref="SalonLogoRules.Box"/>).</summary>
public sealed record SalonLogoPicture(string Path, int Width, int Height)
{
    public static SalonLogoPicture Of(SalonLogoEntry logo)
    {
        ArgumentNullException.ThrowIfNull(logo);
        var box = SalonLogoRules.Box(logo.Size);
        return new SalonLogoPicture(SalonLogoAddress.For(logo.Id, logo.Version), box.Width, box.Height);
    }
}

/// <param name="Name">The salon's name: the alt text of its logo.</param>
/// <param name="Current">The logo as clients see it; null when there is none.</param>
/// <param name="Accept">The kinds of file the picker offers; the server judges the bytes whatever was picked.</param>
/// <param name="Flash">Confirmation left by the previous request (post-redirect-get), if any.</param>
/// <param name="Problem">Why the last file was refused, if it was.</param>
public sealed record SalonLogoFormModel(string Name, SalonLogoPicture? Current, string Accept, string? Flash, string? Problem)
{
    public static string Anchor => SalonLogoForm.Anchor;

    public static string UploadPath => SalonLogoForm.UploadPath;

    public static string RemovePath => SalonLogoForm.RemovePath;

    public static int MaxKilobytes => PictureRules.MaxKilobytes;

    public static int RecommendedMinHeight => SalonLogoRules.RecommendedMinHeight;

    public static int LongestSide => PictureRules.LogoLongestSide;
}