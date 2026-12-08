using Salon.Core.Settings;

namespace Salon.Core.Staff;

/// <summary>
/// What the salon's team page says about a person (ADR 0109): a role line ("Hairdresser") and a few sentences, both
/// optional and plain text. Pure.
/// </summary>
public static class StaffProfileRules
{
    /// <summary>The role line, trimmed; null when blank.</summary>
    public static string? NormalizeTitle(string? title) => string.IsNullOrWhiteSpace(title) ? null : title.Trim();

    /// <summary>The bio trimmed, with every line break written as one character (as the browser counts them); null when blank.</summary>
    public static string? NormalizeBio(string? bio)
        => string.IsNullOrWhiteSpace(bio) ? null : bio.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Trim();

    public static bool TitleFits(string? title) => NormalizeTitle(title) is not { } text || text.Length <= StaffMember.TitleMaxLength;

    public static bool BioFits(string? bio) => NormalizeBio(bio) is not { } text || text.Length <= StaffMember.BioMaxLength;

    /// <summary>True when the text holds something that reads as a tag; the same rule as the salon's own intro (ADR 0108).</summary>
    public static bool HasTags(string? text) => AboutRules.HasTags(text);

    /// <summary>The first word of the name, as a client says it: "Anna" of "Anna Kowalska"; the whole name when it is one word.</summary>
    public static string FirstName(string displayName)
    {
        ArgumentNullException.ThrowIfNull(displayName);
        var words = displayName.Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return words.Length == 0 ? displayName : words[0];
    }
}