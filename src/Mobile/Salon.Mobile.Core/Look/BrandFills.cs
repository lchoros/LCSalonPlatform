namespace Salon.Mobile.Core.Look;

/// <summary>
/// The salon's colour where it fills a shape (ADR 0127): the main button, the chosen day, time, face and chip, and the
/// tick in a ticked box. In the light these are exactly the colours they always were. On the dark page a large bright
/// area glows, so the button takes a matt version of the colour and a chosen thing a tonal one, both with near-white
/// words. The light tint stays for small ink (links, rings, the Book tag, the tick's box), which is
/// <see cref="BrandPalette.Brand"/>.
/// </summary>
/// <param name="ButtonFill">The main button of a step (Continue, Send code, Try again, Book another appointment).</param>
/// <param name="ButtonFillBusy">That button while its call is on its way.</param>
/// <param name="ChosenFill">The chosen day, time and face.</param>
/// <param name="ChosenEdge">Their edge.</param>
/// <param name="ChosenChipFill">The chosen filter chip (in the light the colour's soft wash, as before).</param>
/// <param name="ChosenChipInk">Its words (in the light the colour's deep shade, as before).</param>
/// <param name="TickMark">The tick inside a ticked box, which is filled with <see cref="BrandPalette.Brand"/>.</param>
public sealed record BrandFills(string ButtonFill, string ButtonFillBusy, string ChosenFill, string ChosenEdge, string ChosenChipFill, string ChosenChipInk, string TickMark)
{
    /// <summary>The resource key of the chosen edge's width (a number, so not among <see cref="Resources"/>).</summary>
    public const string EdgeWidthKey = "ChosenEdgeWidth";
    /// <summary>Near-white words on the dark page's fills: Tailwind's slate-50.</summary>
    public const string DarkWords = "#F8FAFC";

    /// <summary>
    /// Each colour's fills on the dark (purple-slate) page, all in the hue of the web's brand shade. The button and its busy
    /// step: saturation halved and no more than 30 %, lightness set so that slate-50 words read at about 4.9 to 1 (busy
    /// 5.5) and the button stands off the page at about 3.5 to 1 (busy 3.1). The chosen tint: the colour's own saturation
    /// up to 40 %, a deep tone (luminance 0.065) that is lighter than a tile, so it stands off one at about 1.6 to 1, and
    /// darker than the button, with its light edge at 3.4 to 1 or more on it. Checked in DarkContrastTests.
    /// </summary>
    private static readonly Dictionary<string, (string Button, string Busy, string Chosen)> DarkFills = new(StringComparer.Ordinal)
    {
        ["purple"] = ("#7064AC", "#685BA7", "#493C8B"),
        ["lavender"] = ("#70698F", "#696185", "#4B4078"),
        ["sage"] = ("#597468", "#536B61", "#2E4F40"),
        ["blue"] = ("#597188", "#52687E", "#2D4B68"),
        ["rose"] = ("#8C6271", "#825B68", "#71354A"),
        ["charcoal"] = ("#6A6E75", "#62666D", "#434953"),
    };

    /// <summary>Each colour under the app's resource key, in the order of <c>Colors.xaml</c>.</summary>
    public IReadOnlyList<KeyValuePair<string, string>> Resources =>
    [
        new(nameof(ButtonFill), ButtonFill),
        new(nameof(ButtonFillBusy), ButtonFillBusy),
        new(nameof(ChosenFill), ChosenFill),
        new(nameof(ChosenEdge), ChosenEdge),
        new(nameof(ChosenChipFill), ChosenChipFill),
        new(nameof(ChosenChipInk), ChosenChipInk),
        new(nameof(TickMark), TickMark),
    ];

    /// <summary>
    /// The width of a chosen chip's, day's and time's edge: 1 in the light, as it always was; 2 on the dark page, where the
    /// owner wanted a chosen thing to be "darker purple, outline or something that will look cool" (2026-12-09).
    /// </summary>
    public static double EdgeWidth(PhoneTheme theme)
    {
        return theme == PhoneTheme.Dark ? 2 : 1;
    }

    /// <summary>The fills of a salon colour (<paramref name="palette"/>, already in the shades of <paramref name="theme"/>).</summary>
    public static BrandFills For(BrandPalette palette, PhoneTheme theme)
    {
        ArgumentNullException.ThrowIfNull(palette);
        if (theme == PhoneTheme.Light)
        {
            return new BrandFills(palette.Brand, palette.BrandStrong, palette.Brand, palette.Brand, palette.BrandSoft, palette.BrandDeep, palette.OnBrand);
        }

        var (button, busy, chosen) = DarkFills.TryGetValue(palette.Name, out var fills) ? fills : DarkFills[BrandPalettes.DefaultName];
        var light = BrandPalettes.For(palette.Name);
        return new BrandFills(button, busy, chosen, ChosenEdge: palette.Brand, ChosenChipFill: chosen, ChosenChipInk: palette.OnBrand, TickMark: light.BrandDeep);
    }
}