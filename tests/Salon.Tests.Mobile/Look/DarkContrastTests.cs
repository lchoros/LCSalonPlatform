using Salon.Mobile.Core.Look;

namespace Salon.Tests.Mobile.Look;

/// <summary>
/// The app follows the phone's light or dark setting (ADR 0127), and every button colour a salon may choose stays
/// readable in both: words at 4.5 to 1 (WCAG AA), edges and large marks at 3 to 1 (non-text contrast). Calculated for
/// every colour name in both settings, against the page's own colours of that setting (<see cref="PagePalettes"/>).
/// </summary>
public class DarkContrastTests
{
    public static TheoryData<string, PhoneTheme> ColoursInBothSettings
    {
        get
        {
            var data = new TheoryData<string, PhoneTheme>();
            foreach (var palette in BrandPalettes.All)
            {
                data.Add(palette.Name, PhoneTheme.Light);
                data.Add(palette.Name, PhoneTheme.Dark);
            }

            return data;
        }
    }

    public static TheoryData<string> Colours => new(BrandPalettes.All.Select(p => p.Name));

    public static TheoryData<PhoneTheme> Settings => new(PhoneTheme.Light, PhoneTheme.Dark);

    [Theory]
    [MemberData(nameof(ColoursInBothSettings))]
    public void Words_on_a_button_read_on_it_and_on_it_pressed(string name, PhoneTheme theme)
    {
        var palette = BrandPalettes.For(name, theme);
        var fills = BrandFills.For(palette, theme);

        Words(palette.OnBrand, fills.ButtonFill, $"{name} {theme}: words on a button");
        Words(palette.OnBrand, fills.ButtonFillBusy, $"{name} {theme}: words on a busy button");
        Words(palette.OnBrand, fills.ChosenFill, $"{name} {theme}: the chosen day, time and face");
        Words(fills.ChosenChipInk, fills.ChosenChipFill, $"{name} {theme}: a chosen chip's name");
        Mark(fills.ChosenEdge, fills.ChosenChipFill, $"{name} {theme}: a chosen chip's edge");
    }

    /// <summary>
    /// The owner, 2026-12-09: "mix of green and purple does not look good on mobile app". The mark under a day with free
    /// times is the salon's colour (its light tint on the dark page), not green, and reads on a tile and, near-white, on
    /// the chosen day.
    /// </summary>
    [Theory]
    [MemberData(nameof(ColoursInBothSettings))]
    public void The_mark_of_a_day_with_times_is_the_salons_colour_and_reads(string name, PhoneTheme theme)
    {
        var palette = BrandPalettes.For(name, theme);
        var fills = BrandFills.For(palette, theme);

        Mark(palette.Brand, PagePalettes.For(theme).Surface, $"{name} {theme}: the mark of a day with times");
        Mark(palette.OnBrand, fills.ChosenFill, $"{name} {theme}: the mark on the chosen day");
    }

    [Theory]
    [MemberData(nameof(ColoursInBothSettings))]
    public void A_button_and_a_chosen_thing_stand_out_from_the_page(string name, PhoneTheme theme)
    {
        var palette = BrandPalettes.For(name, theme);
        var fills = BrandFills.For(palette, theme);
        var page = PagePalettes.For(theme);

        Mark(fills.ButtonFill, page.Page, $"{name} {theme}: the main button against the page");
        Mark(fills.ButtonFillBusy, page.Page, $"{name} {theme}: the busy button against the page");
        Mark(fills.TickMark, palette.Brand, $"{name} {theme}: the tick in its box");

        // A chosen day, time or face shows by its fill (light) or by its edge (dark), against the page and a white tile.
        var chosen = Math.Max(Contrast.Ratio(fills.ChosenFill, page.Page), Contrast.Ratio(fills.ChosenEdge, page.Page));
        chosen.ShouldBeGreaterThanOrEqualTo(Contrast.AaMarks, $"{name} {theme}: a chosen day, time or face on the page");
        var onTile = Math.Max(Contrast.Ratio(fills.ChosenFill, page.Surface), Contrast.Ratio(fills.ChosenEdge, page.Surface));
        onTile.ShouldBeGreaterThanOrEqualTo(Contrast.AaMarks, $"{name} {theme}: a chosen time beside the others");
    }

    /// <summary>
    /// The owner, 2026-12-09: the first dark version's bright pale buttons and chosen blocks were "overwhelming". On the
    /// dark page no large fill is bright: the button is a matt mid tone of the colour's own hue, and a chosen thing is the
    /// colour's deep tint with a light edge (ADR 0127).
    /// </summary>
    [Theory]
    [MemberData(nameof(Colours))]
    public void On_the_dark_page_large_fills_are_matt_and_chosen_things_tonal(string name)
    {
        var light = BrandPalettes.For(name);
        var dark = BrandPalettes.For(name, PhoneTheme.Dark);
        var fills = BrandFills.For(dark, PhoneTheme.Dark);

        var (hue, saturation, _) = Hsl(fills.ButtonFill);
        var (webHue, webSaturation, _) = Hsl(light.Brand);
        saturation.ShouldBeLessThanOrEqualTo(Math.Min(webSaturation / 2, 0.30) + 0.02, $"{name}: the button is matt");
        if (webSaturation > 0.05)
        {
            HueApart(hue, webHue).ShouldBeLessThanOrEqualTo(4, $"{name}: the button is the salon's own hue");
        }

        Contrast.Luminance(fills.ButtonFill).ShouldBeLessThan(0.2, $"{name}: the button is a mid tone, not a pale block");
        Contrast.Luminance(fills.ButtonFillBusy).ShouldBeLessThan(Contrast.Luminance(fills.ButtonFill), $"{name}: busy is a step darker");
        // A chosen thing is a deep tone of the colour: darker than the button, yet lighter than an unchosen tile so that
        // it does not sink into the dark page (the first deep tint was 1.0 to 1 against a tile in blue and charcoal).
        Contrast.Luminance(fills.ChosenFill).ShouldBeLessThan(Contrast.Luminance(fills.ButtonFill), $"{name}: a chosen thing is darker than the button");
        Contrast.Luminance(fills.ChosenFill).ShouldBeGreaterThan(Contrast.Luminance(PagePalettes.Dark.Surface), $"{name}: a chosen thing is lighter than a tile");
        Contrast.Ratio(fills.ChosenFill, PagePalettes.Dark.Surface).ShouldBeGreaterThanOrEqualTo(1.5, $"{name}: a chosen thing stands off a tile by its fill too");
        fills.ChosenChipFill.ShouldBe(fills.ChosenFill, $"{name}: a chosen chip is chosen the same way");
        fills.ChosenChipInk.ShouldBe(dark.OnBrand, $"{name}: with the same light words");
        Mark(fills.ChosenEdge, fills.ChosenFill, $"{name}: a chosen thing's light edge on its deep tint");
        Mark(fills.ChosenEdge, PagePalettes.Dark.Surface, $"{name}: a chosen time's edge beside the others");
        dark.OnBrand.ShouldBe(BrandFills.DarkWords, $"{name}: near-white words on the fills");

        // The button ready and the button not yet allowed are told apart by more than their words.
        Contrast.Ratio(fills.ButtonFill, PagePalettes.Dark.WaitingFill).ShouldBeGreaterThanOrEqualTo(2, $"{name}: ready against waiting");
    }

    [Theory]
    [MemberData(nameof(ColoursInBothSettings))]
    public void The_colour_as_words_reads_on_everything_it_sits_on(string name, PhoneTheme theme)
    {
        var palette = BrandPalettes.For(name, theme);
        var page = PagePalettes.For(theme);

        Words(palette.Brand, page.Page, $"{name} {theme}: links on the page, the sheets' way back");
        Words(palette.Brand, page.CardFill, $"{name} {theme}: Choose and Change in a grey card");
        Words(palette.Brand, page.Surface, $"{name} {theme}: outlined buttons, the Book tag, a chosen chip's count, a face's initials");
        Words(palette.Brand, palette.BrandSoft, $"{name} {theme}: the letter in its circle, the offline and done marks");
        Words(palette.Brand, palette.BrandMist, $"{name} {theme}: a row's opened options");
        Words(palette.BrandDeep, palette.BrandSoft, $"{name} {theme}: a chosen chip's name");
        Words(palette.BrandPale, page.Page, $"{name} {theme}: the palest words");
        Words(page.InkSoft, palette.BrandMist, $"{name} {theme}: an option's name on the misty wash");
    }

    [Theory]
    [MemberData(nameof(ColoursInBothSettings))]
    public void The_colour_as_a_ring_a_tick_or_a_button_stands_out_from_the_page(string name, PhoneTheme theme)
    {
        var palette = BrandPalettes.For(name, theme);
        var page = PagePalettes.For(theme);

        Mark(palette.Brand, page.Page, $"{name} {theme}: a face's ring, a chosen chip's edge, the done tick, a button");
        Mark(palette.Brand, page.Surface, $"{name} {theme}: a face's ring round its white disc");
    }

    /// <summary>
    /// The softer edges (outlined buttons, day tiles, the arrows' rings, the Book tag) on the dark page. In the light
    /// they are the web's own pale shades (the purple's edge on white is 1.7 to 1), unchanged by ADR 0127.
    /// </summary>
    [Theory]
    [MemberData(nameof(Colours))]
    public void On_the_dark_page_the_softer_edges_still_stand_out(string name)
    {
        var palette = BrandPalettes.For(name, PhoneTheme.Dark);
        var page = PagePalettes.Dark;

        foreach (var (edge, what) in new[] { (palette.BrandEdge, "outlined buttons, day tiles, the arrows' rings"), (palette.BrandLine, "the Book tag, the options' chevron") })
        {
            Mark(edge, page.Page, $"{name}: {what} on the page");
            Mark(edge, page.Surface, $"{name}: {what} round a white thing");
            Mark(edge, page.CardFill, $"{name}: {what} in a grey card");
            Mark(edge, palette.BrandMist, $"{name}: {what} on the misty wash");
        }
    }

    [Theory]
    [MemberData(nameof(Settings))]
    public void The_pages_own_words_read_in_both_settings(PhoneTheme theme)
    {
        var page = PagePalettes.For(theme);

        foreach (var ground in new[] { page.Page, page.Surface, page.CardFill })
        {
            Words(page.Ink, ground, $"{theme}: titles, names, values");
            Words(page.InkSoft, ground, $"{theme}: sentences and labels");
            Words(page.Danger, ground, $"{theme}: an error under a field, Required");
        }

        Words(page.MutedInk, page.Page, $"{theme}: hints on the page");
        Words(page.MutedInk, page.Surface, $"{theme}: hints in a white card");
        Words(page.CountInk, page.CountFill, $"{theme}: a chip's count");
        Words(page.CountInk, page.Page, $"{theme}: a subcategory's heading");
        Words(page.PaleInk, page.Surface, $"{theme}: a chip with nothing under the search");
        Words(page.Danger, page.DangerSoft, $"{theme}: the message at the top");
    }

    /// <summary>
    /// The owner, 2026-12-09: first "maybe different color than full black … text that nice match it", then, later that
    /// day, "on dark theme try to use purple for all". The dark page is a deep, quiet purple-slate in the hue of the
    /// purple brand (the light look's purple, unchanged), the same for every salon colour: calm, not violet, so its
    /// surfaces stay low in saturation; its words and hints carry the same faint cast and are not pure white.
    /// </summary>
    [Fact]
    public void The_dark_page_is_a_quiet_purple_slate_not_black_and_its_words_match_it()
    {
        var page = PagePalettes.Dark;
        var (purple, _, _) = Hsl(BrandPalettes.For("purple", PhoneTheme.Light).Brand);

        foreach (var (ground, what) in new[] { (page.Page, "the page"), (page.CardFill, "a grey card"), (page.Surface, "a tile") })
        {
            var (hue, saturation, lightness) = Hsl(ground);
            HueApart(hue, purple).ShouldBeLessThanOrEqualTo(10, $"{what} is in the purple brand's hue");
            saturation.ShouldBeInRange(0.1, 0.3, $"{what} carries a quiet purple cast, not violet");
            lightness.ShouldBeLessThan(0.2, $"{what} is dark");
            Contrast.Ratio(ground, "#000000").ShouldBeGreaterThanOrEqualTo(1.12, $"{what} is not black (stone-950 was 1.07)");
        }

        foreach (var (ink, what) in new[] { (page.Ink, "titles"), (page.InkSoft, "sentences"), (page.MutedInk, "hints") })
        {
            ink.ShouldNotBe("#FFFFFF", what);
            var (hue, saturation, lightness) = Hsl(ink);
            HueApart(hue, purple).ShouldBeLessThanOrEqualTo(10, $"{what} carry the page's faint cast");
            saturation.ShouldBeInRange(0.05, 0.2, $"{what} are a grey or white with a faint cast");
            lightness.ShouldBeLessThan(0.95, $"{what} are not pure white");
        }
    }

    /// <summary>
    /// Pairs the dark set keeps that the light set (ADR 0115, unchanged) does not quite: grey words in a grey card (light
    /// 4.3), the waiting button (light 3.9), the edges of fields (light 1.4) and, before it took the salon's colour, the green mark (light 2.5). ADR 0127.
    /// </summary>
    [Fact]
    public void The_dark_page_keeps_what_the_light_one_falls_short_of()
    {
        var page = PagePalettes.Dark;

        Words(page.MutedInk, page.CardFill, "a length or a caption in a grey card");
        Words(page.WaitingInk, page.WaitingFill, "Continue before it is allowed");
        Mark(page.LineStrong, page.Page, "a field's, a chip's or a time's edge on the page");
        Mark(page.LineStrong, page.Surface, "a field's edge round its own fill");
        Mark(page.Danger, page.Surface, "a wrong field's red edge");
        Mark(page.DangerStrike, page.Surface, "the line through a day with no times");
        Mark(page.DangerEdge, page.Page, "the dashed edge of a day with no times");
    }

    private static void Words(string ink, string ground, string what)
    {
        Contrast.Ratio(ink, ground).ShouldBeGreaterThanOrEqualTo(Contrast.AaText, $"{what}: {ink} on {ground}");
    }

    private static void Mark(string mark, string ground, string what)
    {
        Contrast.Ratio(mark, ground).ShouldBeGreaterThanOrEqualTo(Contrast.AaMarks, $"{what}: {mark} on {ground}");
    }

    /// <summary>Hue (0 to 360), saturation and lightness (0 to 1) of a "#RRGGBB" colour.</summary>
    private static (double Hue, double Saturation, double Lightness) Hsl(string hex)
    {
        var rgb = Convert.ToInt32(hex.TrimStart('#'), 16);
        double r = ((rgb >> 16) & 0xFF) / 255.0, g = ((rgb >> 8) & 0xFF) / 255.0, b = (rgb & 0xFF) / 255.0;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var lightness = (max + min) / 2;
        if (max - min < 1e-9)
        {
            return (0, 0, lightness);
        }

        var d = max - min;
        var saturation = lightness > 0.5 ? d / (2 - max - min) : d / (max + min);
        var hue = max == r ? ((g - b) / d) + (g < b ? 6 : 0) : max == g ? ((b - r) / d) + 2 : ((r - g) / d) + 4;
        return (hue * 60, saturation, lightness);
    }

    private static double HueApart(double first, double second)
    {
        var apart = Math.Abs(first - second) % 360;
        return Math.Min(apart, 360 - apart);
    }
}