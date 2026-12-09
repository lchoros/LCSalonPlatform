namespace Salon.Web.Framework.Ui;

/// <summary>
/// The owner's photo form on the "About us" tab (ADR 0117). The SalonPhotos slice owns the posts and the AboutUs slice
/// the page; the form sits on that page through a view component. Neither slice may reference the other, so the
/// addresses and the keys of the answers are named here once.
/// </summary>
public static class SalonPhotoForm
{
    /// <summary>The route of the posts, under the tab they belong to.</summary>
    public const string Route = "admin/settings/about-us/photos";

    /// <summary>The id of the form's section: the posts answer by going back to it, so a phone is not left at the top of the page.</summary>
    public const string Anchor = "salon-photos";

    /// <summary>
    /// The keys the posts leave their answer under. Not the page's own confirmation key: the "About us" tab shows that one
    /// at its top, and an answer about a photo belongs beside the photos.
    /// </summary>
    public const string FlashKey = "SalonPhotos.Flash";

    public const string ProblemKey = "SalonPhotos.Problem";

    /// <summary>Where a photo is added.</summary>
    public const string AddPath = "/" + Route;

    /// <summary>Where every post goes back to.</summary>
    public const string ReturnPath = "/admin/settings/about-us#" + Anchor;

    public static string MovePath(Guid photoId) => $"{AddPath}/{photoId}/move";

    public static string RemovePath(Guid photoId) => $"{AddPath}/{photoId}/remove";
}
