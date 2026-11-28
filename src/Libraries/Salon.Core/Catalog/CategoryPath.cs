namespace Salon.Core.Catalog;

/// <summary>
/// A category as a price list file writes it (ADR 0101): "Hair" for a top-level category, "Hair > Women" for a
/// subcategory, the two names split at the first "&gt;" with any spaces around them. Pure.
/// </summary>
public static class CategoryPath
{
    public const char Separator = '>';

    /// <summary>The form the export writes: "Hair &gt; Women".</summary>
    public static string Format(string parent, string? subcategory)
    {
        ArgumentNullException.ThrowIfNull(parent);
        return subcategory is null ? parent : $"{parent} {Separator} {subcategory}";
    }

    /// <summary>
    /// The top-level name and, when the text names one, the subcategory, both trimmed. A blank side is left out:
    /// "Hair &gt;" is "Hair", and "&gt; Women" is the top-level "Women". Null for a blank text.
    /// </summary>
    public static (string Parent, string? Subcategory)? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var at = text.IndexOf(Separator, StringComparison.Ordinal);
        if (at < 0)
        {
            return (text.Trim(), null);
        }

        var parent = text[..at].Trim();
        var subcategory = text[(at + 1)..].Trim();
        return (parent.Length, subcategory.Length) switch
        {
            (0, 0) => null,
            (0, _) => (subcategory, null),
            (_, 0) => (parent, null),
            _ => (parent, subcategory),
        };
    }

    /// <summary>Each name the text holds fits a category (<see cref="ServiceRules.CategoryNameMaxLength"/>); a blank text fits.</summary>
    public static bool Fits(string? text)
        => Parse(text) is not { } path
           || (path.Parent.Length <= ServiceRules.CategoryNameMaxLength && (path.Subcategory?.Length ?? 0) <= ServiceRules.CategoryNameMaxLength);
}