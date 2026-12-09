namespace Salon.Services.ClientPortal;

/// <summary>
/// Where a personal link leads (ADR 0113), for the messages that carry it and the pages that open it. The full address
/// is under "My bookings", so the client's own cookie may be set on it; the short one, for a text, only forwards there,
/// as the short link of a visit does (ADR 0031).
/// </summary>
public static class ClientAccessLinkPaths
{
    /// <summary>The page that emails the link, and the prefix of every link: <c>/my-bookings/link/{secret}</c>.</summary>
    public const string LinkPrefix = "/my-bookings/link";

    /// <summary>The short address in a text: <c>/m/{secret}</c>, "m" for "my bookings".</summary>
    public const string ShortPrefix = "/m";

    public static string LinkPath(string token) => $"{LinkPrefix}/{Uri.EscapeDataString(token)}";

    public static string ShortPath(string token) => $"{ShortPrefix}/{Uri.EscapeDataString(token)}";
}