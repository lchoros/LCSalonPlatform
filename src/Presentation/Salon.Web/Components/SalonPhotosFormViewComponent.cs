using Microsoft.AspNetCore.Mvc;
using Salon.Core.Pictures;
using Salon.Core.Settings;
using Salon.Services.Settings;
using Salon.Web.Framework.Ui;

namespace Salon.Web.Components;

/// <summary>
/// The photos of the salon on the owner's "About us" tab (ADR 0117): the gallery in its order, each photo with its
/// description and buttons to move it or remove it, and a form to add one while there is room. A view component, not a
/// slice: the page belongs to the AboutUs slice and the posts to the SalonPhotos slice, and neither may reference the
/// other. It also shows what the last post left behind, the confirmation or the reason a file was refused.
/// </summary>
public sealed class SalonPhotosFormViewComponent(ISalonPhotoService photos) : ViewComponent
{
    public async Task<IViewComponentResult> InvokeAsync()
    {
        var gallery = await photos.ListAsync(HttpContext.RequestAborted);
        var items = gallery
            .Select((photo, index) => new SalonPhotoItem(
                photo.Description,
                SalonPhotoAddress.For(photo.Id, photo.Version),
                SalonPhotoForm.MovePath(photo.Id),
                SalonPhotoForm.RemovePath(photo.Id),
                CanMoveUp: index > 0,
                CanMoveDown: index < gallery.Count - 1))
            .ToList();
        return View(new SalonPhotosFormModel(
            items,
            SalonPhotoForm.Anchor,
            SalonPhotoForm.AddPath,
            string.Join(',', PictureRules.ContentTypes),
            TempData[SalonPhotoForm.FlashKey] as string,
            TempData[SalonPhotoForm.ProblemKey] as string));
    }
}

/// <param name="Description">What the photo shows, written beside it; the picture itself is then decorative.</param>
/// <param name="CanMoveUp">False for the first photo: its "Move up" is shown switched off, so the buttons stay in line.</param>
public sealed record SalonPhotoItem(string Description, string PhotoPath, string MovePath, string RemovePath, bool CanMoveUp, bool CanMoveDown);

/// <param name="Anchor">The section's id; the posts come back to it.</param>
/// <param name="AddPath">Where a photo is posted; the SalonPhotos slice owns it.</param>
/// <param name="Accept">The kinds of file the picker offers; the server judges the bytes whatever was picked.</param>
/// <param name="Flash">Confirmation left by the previous request (post-redirect-get), if any.</param>
/// <param name="Problem">Why the last file was refused, if it was.</param>
public sealed record SalonPhotosFormModel(IReadOnlyList<SalonPhotoItem> Photos, string Anchor, string AddPath, string Accept, string? Flash, string? Problem)
{
    public static int MaxPhotos => SalonPhotoRules.MaxPhotos;

    public static int MaxKilobytes => PictureRules.MaxKilobytes;

    public static int DescriptionMaxLength => SalonPhotoRules.DescriptionMaxLength;

    public bool HasPhotos => Photos.Count > 0;

    /// <summary>False once the gallery is full: the form gives way to a sentence saying so.</summary>
    public bool CanAdd => SalonPhotoRules.CanAdd(Photos.Count);
}
