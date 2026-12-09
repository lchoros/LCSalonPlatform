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

    /// <summary>
    /// A refused description (follow-up 2026-12-09) comes back beside its own photo, with the words as typed: the photo's
    /// id, the text and the reason, in that order, as one array of strings. One array, not three strings: the cookie
    /// that carries the answer turns a string that reads as a Guid or a date into one, and typed words may read as a date.
    /// </summary>
    public const string RefusedKey = "SalonPhotos.Refused";

    /// <summary>
    /// The most of a refused text carried back to the form. A browser never sends more than the field's
    /// <c>maxlength</c>; a crafted post could, and the answer travels in a cookie.
    /// </summary>
    public const int RefusedTextMaxLength = 1000;

    /// <summary>Where a photo is added.</summary>
    public const string AddPath = "/" + Route;

    /// <summary>Where every post goes back to.</summary>
    public const string ReturnPath = "/admin/settings/about-us#" + Anchor;

    public static string MovePath(Guid photoId) => $"{AddPath}/{photoId}/move";

    public static string RemovePath(Guid photoId) => $"{AddPath}/{photoId}/remove";

    public static string DescribePath(Guid photoId) => $"{AddPath}/{photoId}/description";
}