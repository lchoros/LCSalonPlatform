namespace Salon.Core.Settings;

/// <summary>
/// How the salon's pages look (ADR 0105): the colour of its buttons and chosen states, picked by the owner from
/// <see cref="ButtonColours.All"/>. The salon's booking pages and its back office wear it.
/// </summary>
public sealed class LookSettings : ISettings
{
    public string ButtonColour { get; set; } = ButtonColours.Default;
}

/// <summary>The colours a salon may give its buttons (ADR 0105), each a set of shades in the stylesheet. Pure.</summary>
public static class ButtonColours
{
    /// <summary>The purple every page wore before the choice existed.</summary>
    public const string Default = "purple";

    /// <summary>In the order the settings page offers them; each is the value of <c>data-accent</c> on the page.</summary>
    public static IReadOnlyList<string> All { get; } = [Default, "lavender", "sage", "blue", "rose", "charcoal"];

    public static bool IsOffered(string? colour) => colour is not null && All.Contains(colour);

    /// <summary>
    /// The colour to show, and the value of <c>data-accent</c> on every page of the salon: the one saved, or the default
    /// when what is saved is no longer offered.
    /// </summary>
    public static string Normalize(string? colour) => IsOffered(colour) ? colour! : Default;
}