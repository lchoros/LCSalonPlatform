using Salon.Mobile.Core.Look;

namespace Salon.Tests.Mobile.Look;

/// <summary>
/// Every colour a salon may choose keeps the app readable (WCAG AA, 4.5 to 1 for words), as the web's sets do (ADR 0105):
/// the words on a button and on a pressed or busy button, the colour as words on the page, on a card, on white, on its
/// own soft and misty washes, the deep words on the soft wash (a chosen chip), and the pale words on the page.
/// </summary>
public class ContrastTests
{
    /// <summary>The app's page (stone-50), its cards (slate-100) and its fields, as in Colors.xaml.</summary>
    private const string Page = "#FAFAF9";
    private const string Card = "#F1F5F9";
    private const string White = "#FFFFFF";

    public static TheoryData<string> Colours => new(BrandPalettes.All.Select(p => p.Name));

    [Fact]
    public void The_ratio_is_wcags()
    {
        Contrast.Ratio("#FFFFFF", "#000000").ShouldBe(21, 0.001);
        Contrast.Ratio("#777777", "#777777").ShouldBe(1, 0.001);
        // Tailwind's slate-500 on white, which the app's waiting button relies on (4.76 to 1).
        Contrast.Ratio("#64748B", "#FFFFFF").ShouldBe(4.76, 0.01);
        Should.Throw<FormatException>(() => Contrast.Ratio("#12345", "#FFFFFF"));
    }

    [Theory]
    [MemberData(nameof(Colours))]
    public void Words_on_the_colour_read_on_a_button_and_on_a_pressed_one(string name)
    {
        var palette = BrandPalettes.For(name);

        Contrast.Ratio(palette.OnBrand, palette.Brand).ShouldBeGreaterThanOrEqualTo(Contrast.AaText, $"{name}: words on a button, the chosen day, time and face");
        Contrast.Ratio(palette.OnBrand, palette.BrandStrong).ShouldBeGreaterThanOrEqualTo(Contrast.AaText, $"{name}: words on a busy button");
    }

    [Theory]
    [MemberData(nameof(Colours))]
    public void The_colour_as_words_reads_on_everything_it_sits_on(string name)
    {
        var palette = BrandPalettes.For(name);

        Contrast.Ratio(palette.Brand, Page).ShouldBeGreaterThanOrEqualTo(Contrast.AaText, $"{name}: links on the page");
        Contrast.Ratio(palette.Brand, Card).ShouldBeGreaterThanOrEqualTo(Contrast.AaText, $"{name}: Choose and Change in a card");
        Contrast.Ratio(palette.Brand, White).ShouldBeGreaterThanOrEqualTo(Contrast.AaText, $"{name}: outlined buttons, the Book tag, a chosen chip's count");
        Contrast.Ratio(palette.Brand, palette.BrandSoft).ShouldBeGreaterThanOrEqualTo(Contrast.AaText, $"{name}: the letter in its circle");
        Contrast.Ratio(palette.Brand, palette.BrandMist).ShouldBeGreaterThanOrEqualTo(Contrast.AaText, $"{name}: a row's opened options");
        Contrast.Ratio(palette.BrandDeep, palette.BrandSoft).ShouldBeGreaterThanOrEqualTo(Contrast.AaText, $"{name}: a chosen chip's name");
        Contrast.Ratio(palette.BrandPale, Page).ShouldBeGreaterThanOrEqualTo(Contrast.AaText, $"{name}: the palest words");
    }

    [Theory]
    [MemberData(nameof(Colours))]
    public void The_colour_as_a_ring_or_a_tick_stands_out_from_the_page(string name)
    {
        var palette = BrandPalettes.For(name);

        Contrast.Ratio(palette.Brand, Page).ShouldBeGreaterThanOrEqualTo(Contrast.AaMarks, $"{name}: a face's ring, a chosen chip's edge, the done tick");
    }
}