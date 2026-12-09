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

        Words(palette.OnBrand, palette.Brand, $"{name} {theme}: words on a button, the chosen day, time and face");
        Words(palette.OnBrand, palette.BrandStrong, $"{name} {theme}: words on a busy button");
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
    /// Pairs the dark set keeps that the light set (ADR 0115, unchanged) does not quite: grey words in a grey card (light
    /// 4.3), the waiting button (light 3.9), the edges of fields (light 1.4) and the green mark (light 2.5). ADR 0127.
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
        Mark(page.Free, page.Surface, "the green mark of a day with times");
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
}