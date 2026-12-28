using NodaTime;

namespace Salon.Web.Framework.ClientPortal;

/// <summary>
/// Addresses, the cookie name and the lifetimes of a client's own pages (ADR 0083). The slices and the layout
/// reference these instead of repeating the strings; nothing personal is ever part of an address.
/// </summary>
public static class ClientPortalDefaults
{
    /// <summary>The client's own cookie. It is not the staff cookie (<c>salon.auth</c>) and is never read as one.</summary>
    public const string CookieName = "salon.client";

    /// <summary>The upcoming visits; also the first path the cookie is bound to.</summary>
    public const string VisitsPath = "/my-bookings";

    /// <summary>The booking flow, where a signed-in client is not asked who they are again (ADR 0102).</summary>
    public const string BookPath = Booking.PublicBookingDefaults.BookPath;

    /// <summary>The name of the address parameter that says where to go after signing in or out.</summary>
    public const string ReturnParameter = "return";

    /// <summary>A way back longer than this is not one of ours.</summary>
    public const int ReturnMaxLength = 600;

    public const string SignInPath = VisitsPath + "/sign-in";

    public const string CodePathPrefix = VisitsPath + "/code";

    public const string SignOutPath = VisitsPath + "/sign-out";

    /// <summary>
    /// The page that emails a client their personal link (ADR 0113), where "My bookings" sends a visitor without a
    /// session; every link is under it: <c>/my-bookings/link/{secret}</c>. Written once, in the service layer that puts
    /// links into messages.
    /// </summary>
    public const string LinkPagePath = Salon.Services.ClientPortal.ClientAccessLinkPaths.LinkPrefix;

    /// <summary>Email and password (ADR 0159).</summary>
    public const string PasswordPath = VisitsPath + "/password";

    /// <summary>"Create account": the address, then its code, then the password (ADR 0159).</summary>
    public const string AccountPath = VisitsPath + "/account";

    /// <summary>The same pages for somebody who forgot their password, or never chose one.</summary>
    public const string ForgotPasswordPath = VisitsPath + "/forgot-password";

    /// <summary>Where the password is chosen once the address is proven.</summary>
    public const string ChoosePasswordPath = AccountPath + "/password";

    /// <summary>Where the code texted to a number on another card is entered; the id of its row follows.</summary>
    public const string AccountPhonePath = AccountPath + "/mobile";

    /// <summary>"Continue with Google" (ADR 0163): the button posts here, and the cookie of the trip is sent nowhere else.</summary>
    public const string GooglePath = VisitsPath + "/google";

    /// <summary>Where the client lands on the salon's own host after Google.</summary>
    public const string GoogleDonePath = GooglePath + "/done";

    /// <summary>The one address Google knows, on the platform's host. It only sends the browser on to the salon's.</summary>
    public const string GoogleCallbackPath = "/signin/google";

    /// <summary>What the platform's page says to the salon's when the client changed their mind at Google.</summary>
    public const string GoogleCancelled = "cancelled";

    /// <summary>TempData key of an address to fill in on "Create account", so that it is in no page address.</summary>
    public const string AccountEmailTempDataKey = "AccountEmail";

    /// <summary>The short address of a personal link in a text (ADR 0113): <c>/m/{secret}</c>, which forwards to the link.</summary>
    public const string ShortLinkPrefix = Salon.Services.ClientPortal.ClientAccessLinkPaths.ShortPrefix;

    /// <summary>The session ends after this long without a visit to the pages.</summary>
    public static Duration IdleLifetime { get; } = Duration.FromMinutes(30);

    /// <summary>The session ends this long after the code was entered, however busy it has been.</summary>
    public static Duration AbsoluteLifetime { get; } = Duration.FromHours(12);

    /// <summary>
    /// A client who asked to stay signed in on a device (ADR 0102) stays so this long after the code, without an idle
    /// limit: salons see a regular every four to eight weeks.
    /// </summary>
    public static Duration RememberedLifetime { get; } = Duration.FromDays(90);

    /// <summary>
    /// The paths the cookie is bound to: the client's own pages and the booking flow. The browser sends it nowhere
    /// else, so it never travels to the staff pages. One cookie per path, with the same value.
    /// </summary>
    public static IReadOnlyList<string> CookiePaths { get; } = [VisitsPath, BookPath];

    /// <summary>The page that takes the code; the id is the verification row's, which says nothing about anybody.</summary>
    public static string CodePath(Guid verificationId) => $"{CodePathPrefix}/{verificationId}";

    /// <summary>
    /// Where a sign-in may hand the client back to: only an address inside this salon's booking flow, such as the
    /// last step with its chosen time. Anything else (another site, another part of this one, something odd) is null,
    /// and the caller falls back to its own page. The address is the visitor's to write, so it is never trusted.
    /// </summary>
    public static string? SafeReturn(string? path)
    {
        if (string.IsNullOrEmpty(path) || path.Length > ReturnMaxLength)
        {
            return null;
        }

        var inFlow = path == BookPath || path.StartsWith(BookPath + "/", StringComparison.Ordinal) || path.StartsWith(BookPath + "?", StringComparison.Ordinal);
        if (!inFlow || path.Contains("//", StringComparison.Ordinal) || path.Contains("..", StringComparison.Ordinal) || path.Contains('\\', StringComparison.Ordinal))
        {
            return null;
        }

        foreach (var c in path)
        {
            // No control characters, no spaces, nothing outside ASCII: a real address of ours is already escaped.
            if (c <= ' ' || c > '~')
            {
                return null;
            }
        }

        return path;
    }

    /// <summary><paramref name="address"/> with the way back added, when there is one.</summary>
    public static string WithReturn(string address, string? returnPath)
        => SafeReturn(returnPath) is { } safe ? $"{address}?{ReturnParameter}={Uri.EscapeDataString(safe)}" : address;
}