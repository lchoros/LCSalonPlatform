using System.Globalization;
using System.Text.RegularExpressions;
using Salon.Core.Settings;
using Salon.Web.Framework.Ui;

namespace Salon.Tests.Architecture;

/// <summary>
/// Every variation of a service's letter tile (ADR 0133) is drawn in the stylesheet from the salon's own button colour
/// only (the <c>--color-brand-*</c> shades of ADR 0105, never a colour of its own), and its letter reads at 4.5 to 1 or
/// more on both ends of its fade in every button colour on offer. A variation the handler can pick without a block, a
/// raw colour in a block, or a pair of shades too close to read fails here rather than on a salon's booking page.
/// </summary>
public partial class ServiceTintStylesheetTests
{
    private static readonly string[] Parts = ["--tint-from", "--tint-to", "--tint-ink"];

    public static TheoryData<int> Tints() => [.. Enumerable.Range(1, ServiceTint.Count)];

    public static TheoryData<string, int> ColoursAndTints()
    {
        var data = new TheoryData<string, int>();
        foreach (var colour in ButtonColours.All)
        {
            foreach (var tint in Enumerable.Range(1, ServiceTint.Count))
            {
                data.Add(colour, tint);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Tints))]
    public void Every_tint_the_handler_can_pick_is_drawn_from_the_salons_own_shades(int tint)
    {
        var block = Tint(tint);

        Parts.Where(part => !block.ContainsKey(part)).ShouldBeEmpty($"tint {tint} is missing parts");
        block.Values.ShouldAllBe(value => BrandShade().IsMatch(value) || Angle().IsMatch(value), $"tint {tint} uses only var(--color-brand…) and an angle, so it follows the salon's colour");
    }

    [Fact]
    public void There_is_no_tint_the_handler_never_picks()
    {
        Regex.IsMatch(Stylesheet(), $"data-tint=\"{ServiceTint.Count + 1}\"").ShouldBeFalse();
    }

    [Theory]
    [MemberData(nameof(ColoursAndTints))]
    public void Every_tints_letter_reads_on_both_ends_of_its_fade_in_every_button_colour(string colour, int tint)
    {
        var shades = Shades(colour);
        var block = Tint(tint);
        string Resolve(string part) => shades[BrandShade().Match(block[part]).Groups[1].Value];

        Contrast(Resolve("--tint-ink"), Resolve("--tint-from")).ShouldBeGreaterThanOrEqualTo(4.5, $"{colour} tint {tint}: the letter on the start of the fade");
        Contrast(Resolve("--tint-ink"), Resolve("--tint-to")).ShouldBeGreaterThanOrEqualTo(4.5, $"{colour} tint {tint}: the letter on the end of the fade");
    }

    private static Dictionary<string, string> Tint(int tint)
    {
        var block = Regex.Match(Stylesheet(), $"\\.service-dot\\[data-tint=\"{tint}\"\\]\\s*\\{{([^}}]*)\\}}");
        block.Success.ShouldBeTrue($"no .service-dot[data-tint=\"{tint}\"] block in the stylesheet");
        return TintPart().Matches(block.Groups[1].Value).ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value.Trim());
    }

    private static Dictionary<string, string> Shades(string colour)
    {
        var block = Regex.Match(Stylesheet(), $"\\[data-accent=\"{colour}\"\\]\\s*\\{{([^}}]*)\\}}");
        block.Success.ShouldBeTrue($"no [data-accent=\"{colour}\"] block in the stylesheet");
        return ShadePart().Matches(block.Groups[1].Value).ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value.ToLowerInvariant());
    }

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

    [GeneratedRegex("(--tint-[a-z]+)\\s*:\\s*([^;]+);")]
    private static partial Regex TintPart();

    [GeneratedRegex("^var\\((--color-brand[a-z-]*)\\)$")]
    private static partial Regex BrandShade();

    [GeneratedRegex("^\\d{1,3}deg$")]
    private static partial Regex Angle();

    [GeneratedRegex("(--color-brand[a-z-]*)\\s*:\\s*(#[0-9a-fA-F]{6})")]
    private static partial Regex ShadePart();
}