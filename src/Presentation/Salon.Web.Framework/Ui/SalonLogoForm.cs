namespace Salon.Web.Framework.Ui;

/// <summary>
/// The owner's logo form on the Look tab (ADR 0132). The SalonLogo slice owns the posts and the ButtonColour slice the
/// page; the form sits on that page through a view component. Neither slice may reference the other, so the addresses
/// and the keys of the answers are named here once.
/// </summary>
public static class SalonLogoForm
{
    /// <summary>The route of the posts, under the tab they belong to.</summary>
    public const string Route = "admin/settings/look/logo";

    /// <summary>The id of the form's section: the posts answer by going back to it, so a phone is not left at the top of the page.</summary>
    public const string Anchor = "salon-logo";

    /// <summary>The keys the posts leave their answer under: not the tab's own, which belongs to the colours at its top.</summary>
    public const string FlashKey = "SalonLogo.Flash";

    public const string ProblemKey = "SalonLogo.Problem";

    /// <summary>Where a logo is uploaded.</summary>
    public const string UploadPath = "/" + Route;

    /// <summary>Where the logo is removed.</summary>
    public const string RemovePath = UploadPath + "/remove";

    /// <summary>Where every post goes back to.</summary>
    public const string ReturnPath = "/admin/settings/look#" + Anchor;
}