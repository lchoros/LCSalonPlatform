namespace Salon.Core.Settings;

/// <summary>
/// What the salon says about itself on its "About us" page (ADR 0108): a short introduction, the facilities it has
/// and one link to its page on a social network. All optional; a block the owner left empty is not shown.
/// </summary>
public sealed class AboutSettings : ISettings
{
    /// <summary>Plain text, line breaks kept; null until the owner writes one.</summary>
    public string? Intro { get; set; }

    public Amenities Amenities { get; set; }

    /// <summary>A whole https address (<see cref="AboutRules.IsSocialLink"/>); null for none.</summary>
    public string? SocialLink { get; set; }
}

/// <summary>The facilities a salon may tick on its "About us" page (ADR 0108). A fixed list, so both languages have the words.</summary>
[Flags]
public enum Amenities
{
    None = 0,
    Parking = 1,
    CardPayments = 2,
    ChildFriendly = 4,
    WiFi = 8,
    StepFreeAccess = 16,
}

/// <summary>The rules of what the salon writes about itself (ADR 0108). Pure.</summary>
public static class AboutRules
{
    /// <summary>A few sentences: enough to say who the salon is, short enough to read on a phone.</summary>
    public const int IntroMaxLength = 600;

    public const int SocialLinkMaxLength = 200;

    /// <summary>Every facility, in the order the form and the page list them.</summary>
    public static IReadOnlyList<Amenities> All { get; } =
    [
        Amenities.Parking,
        Amenities.CardPayments,
        Amenities.ChildFriendly,
        Amenities.WiFi,
        Amenities.StepFreeAccess,
    ];

    /// <summary>The facilities ticked, one by one, in the order of <see cref="All"/>.</summary>
    public static IReadOnlyList<Amenities> Ticked(Amenities amenities) => [.. All.Where(amenity => amenities.HasFlag(amenity))];

    /// <summary>The intro trimmed, with every line break written as one character (as the browser counts them); null when blank.</summary>
    public static string? NormalizeIntro(string? intro)
        => string.IsNullOrWhiteSpace(intro) ? null : intro.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Trim();

    /// <summary>True when the text holds something that reads as a tag (<c>&lt;b&gt;</c>, <c>&lt;/p&gt;</c>, <c>&lt;!--</c>).</summary>
    public static bool HasTags(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        for (var i = 0; i + 1 < text.Length; i++)
        {
            if (text[i] == '<' && (char.IsAsciiLetter(text[i + 1]) || text[i + 1] is '/' or '!'))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// True for a whole https address with a real host name and no user name or password in it, at most
    /// <see cref="SocialLinkMaxLength"/> characters. Surrounding spaces are ignored.
    /// </summary>
    public static bool IsSocialLink(string? link)
    {
        if (string.IsNullOrWhiteSpace(link))
        {
            return false;
        }

        var text = link.Trim();
        return text.Length <= SocialLinkMaxLength
            && !text.Any(char.IsWhiteSpace)
            && Uri.TryCreate(text, UriKind.Absolute, out var uri)
            && uri.Scheme == Uri.UriSchemeHttps
            && uri.UserInfo.Length == 0
            && uri.HostNameType == UriHostNameType.Dns
            && uri.Host.Contains('.', StringComparison.Ordinal);
    }

    /// <summary>The link as a reader recognises it: the site without "www." and the page, "facebook.com/studio20".</summary>
    public static string LinkText(string link)
    {
        ArgumentNullException.ThrowIfNull(link);
        if (!Uri.TryCreate(link.Trim(), UriKind.Absolute, out var uri))
        {
            return link.Trim();
        }

        var host = uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? uri.Host[4..] : uri.Host;
        return (host + uri.AbsolutePath).TrimEnd('/');
    }
}