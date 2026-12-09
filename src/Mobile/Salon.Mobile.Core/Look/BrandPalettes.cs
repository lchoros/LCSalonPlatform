namespace Salon.Mobile.Core.Look;

/// <summary>
/// The button colours a salon may choose (ADR 0105) and their shades, the app's own copy (ADR 0122). Pure.
/// </summary>
/// <remarks>
/// Copied from <c>src/Presentation/Salon.Web/Styles/app.css</c>, the <c>[data-accent="…"]</c> blocks (the purple is also
/// the <c>@theme</c> block); the names are the web's <c>ButtonColours.All</c> (<c>Salon.Core.Settings.LookSettings</c>).
/// Keep them in step: a colour added or changed on the web is added or changed here too, or the app wears the purple
/// for it. <c>tests/Salon.Tests.Mobile/Look/BrandPalettesTests.cs</c> reads the web's stylesheet as text and fails when
/// the two differ; the app never references the web.
/// </remarks>
public static class BrandPalettes
{
    /// <summary>The colour every salon wore before the choice existed, and the app's until the salon has answered.</summary>
    public const string DefaultName = "purple";

    private const string White = "#FFFFFF";

    public static BrandPalette Purple { get; } = new(DefaultName, "#5B3FE0", "#4A30C4", "#6F57EA", "#241F6B", "#A19AF3", "#C6C1F9", "#E7E5FD", "#F4F3FE", "#6D5CE8", White);

    /// <summary>A calm purple.</summary>
    public static BrandPalette Lavender { get; } = new("lavender", "#6A5AA8", "#574A8A", "#7C6EB2", "#282240", "#B5ADD4", "#D2CEE5", "#EAE8F3", "#F6F5FA", "#7667AF", White);

    /// <summary>A calm green.</summary>
    public static BrandPalette Sage { get; } = new("sage", "#406D59", "#345949", "#577F6D", "#182922", "#A0B6AC", "#C6D3CD", "#E4EBE8", "#F4F6F5", "#517A68", White);

    /// <summary>A calm blue.</summary>
    public static BrandPalette Blue { get; } = new("blue", "#3D6A96", "#32577B", "#547CA3", "#172839", "#9EB5CB", "#C5D2E0", "#E4EAF0", "#F3F6F9", "#4B749D", White);

    /// <summary>A dusty rose.</summary>
    public static BrandPalette Rose { get; } = new("rose", "#9C4A66", "#803D54", "#A86078", "#3B1C27", "#CEA5B3", "#E1C9D1", "#F1E6EA", "#F9F4F6", "#A55A74", White);

    public static BrandPalette Charcoal { get; } = new("charcoal", "#3B4049", "#30343C", "#53575F", "#16181C", "#9DA0A4", "#C4C6C8", "#E4E4E6", "#F3F4F4", "#6E7278", White);

    /// <summary>In the order the web's settings page offers them.</summary>
    public static IReadOnlyList<BrandPalette> All { get; } = [Purple, Lavender, Sage, Blue, Rose, Charcoal];

    /// <summary>The shades of a colour by its name; the purple for none (an older server) or a name the app does not know.</summary>
    public static BrandPalette For(string? name)
    {
        return All.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.Ordinal)) ?? Purple;
    }
}