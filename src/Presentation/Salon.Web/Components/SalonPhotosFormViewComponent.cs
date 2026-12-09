using Microsoft.AspNetCore.Mvc;
using Salon.Core.Pictures;
using Salon.Core.Settings;
using Salon.Services.Settings;
using Salon.Web.Framework.Ui;

namespace Salon.Web.Components;

/// <summary>
/// The photos of the salon on the owner's "About us" tab (ADR 0117): the gallery in its order, each photo with its
/// description in a field of its own, buttons to move it and a "Remove" that asks first (follow-up 2026-12-09), and a
/// form to add one while there is room. A view component, not a
/// slice: the page belongs to the AboutUs slice and the posts to the SalonPhotos slice, and neither may reference the
/// other. It also shows what the last post left behind, the confirmation or the reason a file was refused.
/// </summary>
public sealed class SalonPhotosFormViewComponent(ISalonPhotoService photos) : ViewComponent
{
    public async Task<IViewComponentResult> InvokeAsync()
    {
        var gallery = await photos.ListAsync(HttpContext.RequestAborted);
        // A refused description comes back to its own photo only, with the words as typed (follow-up 2026-12-09).
        var refusal = TempData[SalonPhotoForm.RefusedKey] is string[] { Length: 3 } left ? (PhotoId: left[0], Typed: left[1], Problem: left[2]) : default;
        var items = gallery
            .Select((photo, index) =>
            {
                var refused = refusal.Problem is not null && string.Equals(refusal.PhotoId, photo.Id.ToString(), StringComparison.Ordinal);
                return new SalonPhotoItem(
                    photo.Description,
                    SalonPhotoAddress.For(photo.Id, photo.Version),
                    SalonPhotoForm.MovePath(photo.Id),
                    SalonPhotoForm.RemovePath(photo.Id),
                    CanMoveUp: index > 0,
                    CanMoveDown: index < gallery.Count - 1)
                {
                    Place = index + 1,
                    DescribePath = SalonPhotoForm.DescribePath(photo.Id),
                    Typed = refused ? refusal.Typed : photo.Description,
                    Problem = refused ? refusal.Problem : null,
                };
            })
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
public sealed record SalonPhotoItem(string Description, string PhotoPath, string MovePath, string RemovePath, bool CanMoveUp, bool CanMoveDown)
{
    /// <summary>Its place in the gallery, 1 first: what the description field's label names it by.</summary>
    public int Place { get; init; }

    /// <summary>Where its description is posted; the SalonPhotos slice owns it.</summary>
    public string DescribePath { get; init; } = string.Empty;

    /// <summary>What the description field holds: the stored words, or what was typed when they were refused.</summary>
    public string Typed { get; init; } = string.Empty;

    /// <summary>Why the description just typed for this photo was refused; null otherwise.</summary>
    public string? Problem { get; init; }

    public string FieldId => $"salon-photo-{Place}-description";

    public string ErrorId => $"salon-photo-{Place}-error";

    /// <summary>The field's <c>aria-invalid</c>.</summary>
    public string Invalid => Problem is null ? "false" : "true";

    /// <summary>The field to correct takes the focus when the page comes back with a refusal.</summary>
    public bool TakesFocus => Problem is not null;
}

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