using System.Globalization;
using System.Text.RegularExpressions;
using Salon.Core.Settings;

namespace Salon.Tests.Architecture;

/// <summary>
/// Every button colour a salon may pick (ADR 0105) has a whole set of shades in the stylesheet, and each set keeps the
/// contrast the purple keeps (WCAG AA): white text on the button, the colour on its soft and misty washes, and the pale
/// text on the page. A colour added to <see cref="ButtonColours.All"/> without its shades, or with shades too light to
/// read, fails here rather than on a salon's booking page.
/// </summary>
public partial class ButtonColourStylesheetTests
{
    private const string Page = "#fafaf9"; // stone-50, the page behind everything
    private const string White = "#ffffff";

    private static readonly string[] Shades = ["", "-strong", "-bright", "-deep", "-line", "-edge", "-soft", "-mist", "-pale"];

    public static TheoryData<string> Colours() => [.. ButtonColours.All];

    [Theory]
    [MemberData(nameof(Colours))]
    public void Every_colour_on_offer_has_all_its_shades(string colour)
    {
        var set = Set(colour);

        Shades.Where(shade => !set.ContainsKey($"--color-brand{shade}")).ShouldBeEmpty($"{colour} is missing shades");
    }

    [Theory]
    [MemberData(nameof(Colours))]
    public void Every_colour_on_offer_keeps_the_contrast_the_purple_keeps(string colour)
    {
        var set = Set(colour);

        Contrast(White, set["--color-brand"]).ShouldBeGreaterThanOrEqualTo(4.5, "white on the button");
        Contrast(White, set["--color-brand-strong"]).ShouldBeGreaterThanOrEqualTo(4.5, "white on the pressed button");
        Contrast(set["--color-brand"], set["--color-brand-soft"]).ShouldBeGreaterThanOrEqualTo(4.5, "the colour on its soft wash");
        Contrast(set["--color-brand"], set["--color-brand-mist"]).ShouldBeGreaterThanOrEqualTo(4.5, "the colour on its misty wash");
        Contrast(set["--color-brand-deep"], set["--color-brand-soft"]).ShouldBeGreaterThanOrEqualTo(4.5, "deep text on the soft wash");
        Contrast(set["--color-brand-pale"], Page).ShouldBeGreaterThanOrEqualTo(4.5, "pale text on the page");
    }

    [Fact]
    public void The_purple_set_is_the_theme_itself()
    {
        var theme = Declarations(ThemePattern().Match(Stylesheet()).Groups[1].Value);

        Set(ButtonColours.Default).ShouldBe(theme.Where(d => d.Key.StartsWith("--color-brand", StringComparison.Ordinal)).ToDictionary(), ignoreOrder: true);
    }

    private static Dictionary<string, string> Set(string colour)
    {
        var block = Regex.Match(Stylesheet(), $"\\[data-accent=\"{colour}\"\\]\\s*\\{{([^}}]*)\\}}");
        block.Success.ShouldBeTrue($"no [data-accent=\"{colour}\"] block in the stylesheet");
        return Declarations(block.Groups[1].Value);
    }

    private static Dictionary<string, string> Declarations(string body)
        => DeclarationPattern().Matches(body).ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value.ToLowerInvariant());

    private static double Contrast(string first, string second)
    {
        var (a, b) = (Luminance(first), Luminance(second));
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    private static double Luminance(string hex)
    {
        double Channel(int at)
        {
            var value = int.Parse(hex.AsSpan(at, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0;
            return value <= 0.03928 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Channel(1)) + (0.7152 * Channel(3)) + (0.0722 * Channel(5));
    }

    private static string Stylesheet() => File.ReadAllText(Path.Combine(SolutionRoot(), "src", "Presentation", "Salon.Web", "Styles", "app.css"));

    private static string SolutionRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Salon.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Salon.slnx not found above " + AppContext.BaseDirectory);
    }

    [GeneratedRegex("@theme\\s*\\{([^}]*)\\}")]
    private static partial Regex ThemePattern();

    [GeneratedRegex("(--color-brand[a-z-]*)\\s*:\\s*(#[0-9a-fA-F]{6})")]
    private static partial Regex DeclarationPattern();
}