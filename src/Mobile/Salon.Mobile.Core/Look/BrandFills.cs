namespace Salon.Mobile.Core.Look;

/// <summary>
/// The salon's colour where it fills a shape (ADR 0127): the main button, the chosen day, time and face, and the tick in a
/// ticked box. In the light these are the colour itself, exactly as before. On the dark page a large bright area glows,
/// so the button takes a matt version of the colour (its own hue, half its saturation and at most 30 %, a mid tone) with
/// near-white words, and a chosen thing is tonal: the colour's deep tint with a light edge and light words. The light
/// tint stays for small ink (links, rings, the Book tag, the tick's box), which is <see cref="BrandPalette.Brand"/>.
/// </summary>
/// <param name="ButtonFill">The main button of a step (Continue, Send code, Try again, Book another appointment).</param>
/// <param name="ButtonFillBusy">That button while its call is on its way.</param>
/// <param name="ChosenFill">The chosen day, time and face.</param>
/// <param name="ChosenEdge">Their edge.</param>
/// <param name="TickMark">The tick inside a ticked box, which is filled with <see cref="BrandPalette.Brand"/>.</param>
public sealed record BrandFills(string ButtonFill, string ButtonFillBusy, string ChosenFill, string ChosenEdge, string TickMark)
{
    /// <summary>Near-white words on the dark page's fills: Tailwind's slate-50.</summary>
    public const string DarkWords = "#F8FAFC";

    /// <summary>
    /// The matt button of each colour on the dark page, then the same a step darker for busy: the web's brand shade's hue,
    /// its saturation halved and no more than 30 %, its lightness set so that slate-50 words read at about 5.4 to 1 and
    /// the button stands off the page at about 3.5 to 1 (busy: 6.1 and 3.1). Checked in DarkContrastTests.
    /// </summary>
    private static readonly Dictionary<string, (string Fill, string Busy)> DarkButtons = new(StringComparer.Ordinal)
    {
        ["purple"] = ("#6A5CA7", "#61559E"),
        ["lavender"] = ("#6A6286", "#625B7C"),
        ["sage"] = ("#546D61", "#4D655A"),
        ["blue"] = ("#536A7F", "#4D6276"),
        ["rose"] = ("#845C69", "#7A5562"),
        ["charcoal"] = ("#63676F", "#5C6066"),
    };

    /// <summary>Each colour under the app's resource key, in the order of <c>Colors.xaml</c>.</summary>
    public IReadOnlyList<KeyValuePair<string, string>> Resources =>
    [
        new(nameof(ButtonFill), ButtonFill),
        new(nameof(ButtonFillBusy), ButtonFillBusy),
        new(nameof(ChosenFill), ChosenFill),
        new(nameof(ChosenEdge), ChosenEdge),
        new(nameof(TickMark), TickMark),
    ];

    /// <summary>The fills of a salon colour (<paramref name="palette"/>, already in the shades of <paramref name="theme"/>).</summary>
    public static BrandFills For(BrandPalette palette, PhoneTheme theme)
    {
        ArgumentNullException.ThrowIfNull(palette);
        if (theme == PhoneTheme.Light)
        {
            return new BrandFills(palette.Brand, palette.BrandStrong, palette.Brand, palette.Brand, palette.OnBrand);
        }

        var (fill, busy) = DarkButtons.TryGetValue(palette.Name, out var button) ? button : DarkButtons[BrandPalettes.DefaultName];
        var light = BrandPalettes.For(palette.Name);
        return new BrandFills(fill, busy, ChosenFill: palette.BrandSoft, ChosenEdge: palette.Brand, TickMark: light.BrandDeep);
    }
}