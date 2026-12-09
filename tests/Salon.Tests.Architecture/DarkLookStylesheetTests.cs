using System.Globalization;
using System.Text.RegularExpressions;
using Salon.Core.Settings;

namespace Salon.Tests.Architecture;

/// <summary>
/// The dark back office (ADR 0128) is one layer of the stylesheet: the colour names the admin already speaks are given
/// deep, quietly purple-cast values inside <c>html { @variant own-dark { … } }</c>, and each button colour a salon may pick has a
/// dark set of its own inside <c>[data-accent="…"] { @variant own-dark { … } }</c>. These tests hold the palette to the
/// contrast floors (WCAG AA, 4.5 to 1 for words) so a re-tune cannot quietly make something unreadable, and keep the
/// surfaces the same for every button colour: only the accent changes.
/// </summary>
public partial class DarkLookStylesheetTests
{
    private static readonly string[] Shades = ["", "-strong", "-bright", "-deep", "-line", "-edge", "-soft", "-mist", "-pale"];

    /// <summary>Every surface words sit on in the back office.</summary>
    private static readonly string[] Surfaces = ["--color-stone-50", "--color-white", "--color-stone-100", "--dark-sidebar", "--dark-field"];

    public static TheoryData<string> Colours() => [.. ButtonColours.All];

    [Fact]
    public void The_dark_layer_is_scoped_to_the_back_office_attribute_and_to_screens()
    {
        var stylesheet = Stylesheet();

        // The variant: data-theme="dark", or "device" on a device set to dark; on a screen only, so print stays light.
        var variant = VariantPattern().Match(stylesheet);
        variant.Success.ShouldBeTrue("no @custom-variant own-dark in the stylesheet");
        variant.Value.ShouldContain("@media screen {");
        variant.Value.ShouldContain("[data-theme=\"dark\"]");
        variant.Value.ShouldContain("@media screen and (prefers-color-scheme: dark)");
        variant.Value.ShouldContain("[data-theme=\"device\"]");

        // No dark: utilities in the views: the layer lives in the stylesheet alone (ADR 0080).
        stylesheet.ShouldNotContain("@custom-variant dark");
    }

    [Fact]
    public void Words_keep_their_contrast_on_every_dark_surface()
    {
        var neutral = Neutral();

        foreach (var surface in Surfaces)
        {
            foreach (var words in new[] { "--color-stone-900", "--color-stone-800", "--color-stone-700", "--color-stone-600", "--color-stone-500", "--color-slate-800", "--color-slate-600", "--color-slate-500" })
            {
                Contrast(neutral[words], neutral[surface]).ShouldBeGreaterThanOrEqualTo(4.5, $"{words} on {surface}");
            }
        }
    }

    [Fact]
    public void The_dark_surfaces_are_tonal_not_black_and_the_words_are_not_pure_white()
    {
        var neutral = Neutral();

        foreach (var surface in Surfaces)
        {
            neutral[surface].ShouldNotBe("#000000", surface);
            Luminance(neutral[surface]).ShouldBeLessThan(0.02, $"{surface} is a dark surface");
        }

        neutral["--color-stone-900"].ShouldNotBe("#ffffff", "the main words are off-white with a faint purple cast");
        neutral["--dark-ink"].ShouldNotBe("#ffffff");
        // The side menu a step darker than the page, the cards a step lighter (the owner's reference, 2026-12-09).
        Luminance(neutral["--dark-sidebar"]).ShouldBeLessThan(Luminance(neutral["--color-stone-50"]));
        Luminance(neutral["--color-white"]).ShouldBeGreaterThan(Luminance(neutral["--color-stone-50"]));
    }

    [Fact]
    public void The_dark_neutrals_have_a_quiet_purple_cast_not_a_blue_one()
    {
        // The owner, 2026-12-09: "on dark theme try to use purple for all". Calm and dark, not violet: low saturation.
        var neutral = Neutral();

        foreach (var name in Surfaces.Concat(["--color-stone-200", "--color-stone-300", "--color-stone-600", "--color-stone-900"]))
        {
            var (hue, saturation) = HueAndSaturation(neutral[name]);
            hue.ShouldBeInRange(260, 300, $"{name} {neutral[name]} leans purple, not blue");
            saturation.ShouldBeInRange(0.05, 0.3, $"{name} {neutral[name]} is a quiet tint");
        }
    }

    [Theory]
    [InlineData("--color-green-800", "--color-green-50")]
    [InlineData("--color-green-900", "--color-green-100")]
    [InlineData("--color-amber-900", "--color-amber-50")]
    [InlineData("--color-amber-900", "--color-amber-100")]
    [InlineData("--color-red-700", "--color-red-50")]
    [InlineData("--color-red-700", "--color-white")]
    [InlineData("--color-red-800", "--color-red-50")]
    [InlineData("--color-red-900", "--color-red-100")]
    [InlineData("--color-blue-900", "--color-blue-100")]
    [InlineData("--color-sky-900", "--color-sky-100")]
    [InlineData("--color-emerald-800", "--color-white")]
    [InlineData("--color-stone-700", "--color-stone-200")]
    [InlineData("--color-stone-800", "--color-stone-200")]
    public void Status_words_keep_their_contrast_on_their_soft_washes(string words, string wash)
    {
        var neutral = Neutral();

        Contrast(neutral[words], neutral[wash]).ShouldBeGreaterThanOrEqualTo(4.5, $"{words} on {wash}");
    }

    [Theory]
    [MemberData(nameof(Colours))]
    public void Every_colour_on_offer_has_a_whole_dark_set_and_nothing_else(string colour)
    {
        var set = DarkSet(colour);

        Shades.Select(shade => $"--color-brand{shade}").Concat(["--dark-fill", "--dark-fill-strong"])
            .Where(name => !set.ContainsKey(name))
            .ShouldBeEmpty($"{colour} is missing dark shades");
        set.Keys.Where(name => !name.StartsWith("--color-brand", StringComparison.Ordinal) && !name.StartsWith("--dark-fill", StringComparison.Ordinal))
            .ShouldBeEmpty($"{colour} changes a surface; only the accent may change");
    }

    [Theory]
    [MemberData(nameof(Colours))]
    public void Every_colour_on_offer_keeps_its_contrast_in_the_dark(string colour)
    {
        var set = DarkSet(colour);
        var neutral = Neutral();

        // Large fills are muted, with near-white words.
        Contrast(neutral["--dark-ink"], set["--dark-fill"]).ShouldBeGreaterThanOrEqualTo(4.5, "words on the button");
        Contrast(neutral["--dark-ink"], set["--dark-fill-strong"]).ShouldBeGreaterThanOrEqualTo(4.5, "words on the pressed button");
        Saturation(set["--dark-fill"]).ShouldBeLessThanOrEqualTo(0.5, "a large fill is calm, not bright");

        // The light tint is the ink: links, the current tab, rings.
        foreach (var surface in Surfaces)
        {
            Contrast(set["--color-brand"], neutral[surface]).ShouldBeGreaterThanOrEqualTo(4.5, $"the colour as words on {surface}");
            Contrast(set["--color-brand-pale"], neutral[surface]).ShouldBeGreaterThanOrEqualTo(4.5, $"pale words on {surface}");
        }

        // Chips: a deep tint as the fill, the light tint as the words.
        Contrast(set["--color-brand"], set["--color-brand-soft"]).ShouldBeGreaterThanOrEqualTo(4.5, "the colour on its soft wash");
        Contrast(set["--color-brand"], set["--color-brand-mist"]).ShouldBeGreaterThanOrEqualTo(4.5, "the colour on its misty wash");
        Contrast(set["--color-brand-deep"], set["--color-brand-soft"]).ShouldBeGreaterThanOrEqualTo(4.5, "deep words on the soft wash");
        Contrast(set["--color-brand-deep"], set["--color-brand-edge"]).ShouldBeGreaterThanOrEqualTo(4.5, "deep words on the edge (a confirmed visit)");
        Contrast(neutral["--color-stone-900"], set["--color-brand-mist"]).ShouldBeGreaterThanOrEqualTo(4.5, "words on a row being pointed at");

        // The calendar's three depths of a visit stay three: soft, edge, fill, each clearly deeper in colour.
        Luminance(set["--color-brand-soft"]).ShouldBeLessThan(Luminance(set["--color-brand-edge"]));
        Luminance(set["--color-brand-edge"]).ShouldBeLessThan(Luminance(set["--dark-fill"]));
    }

    [Fact]
    public void The_calendar_keeps_closed_hours_apart_and_lifts_the_chosen_view_out_of_its_track()
    {
        var neutral = Neutral();

        // Hours outside work a clear step darker than the working card (the first pass had them almost alike).
        var closed = neutral[DarkToken(@"\.cal-cell\.is-off", "background-color")];
        Contrast(neutral["--color-white"], closed).ShouldBeGreaterThanOrEqualTo(1.1, "closed hours against the working card");
        Luminance(closed).ShouldBeLessThan(Luminance(neutral["--color-white"]));

        // Day or week: the chosen one lighter than its track (slate-100), as in the light look, with its words readable.
        var chosen = neutral[DarkToken(@"\.cal-switch a\[aria-current=""page""\]", "background-color")];
        Luminance(chosen).ShouldBeGreaterThan(Luminance(neutral["--color-slate-100"]));
        foreach (var colour in ButtonColours.All)
        {
            Contrast(DarkSet(colour)["--color-brand"], chosen).ShouldBeGreaterThanOrEqualTo(4.5, $"{colour}: the chosen view's words");
        }
    }

    [Fact]
    public void The_reports_meter_is_a_dark_track_with_a_mark_that_shows()
    {
        var neutral = Neutral();
        var track = neutral[DarkToken("meter", "background")];
        var mark = neutral[DarkToken("meter", "background", "&::-webkit-meter-optimum-value")];

        track.ShouldBe(neutral["--color-stone-100"]);
        Contrast(mark, track).ShouldBeGreaterThanOrEqualTo(3, "the filled part of a bar against its track");
        Contrast(mark, neutral["--color-white"]).ShouldBeGreaterThanOrEqualTo(3, "the filled part of a bar against the card");
    }

    [Fact]
    public void The_light_sets_still_come_first_so_the_light_look_is_untouched()
    {
        var stylesheet = Stylesheet();

        foreach (var colour in ButtonColours.All)
        {
            var light = stylesheet.IndexOf($"[data-accent=\"{colour}\"] {{\n    --color-brand:", StringComparison.Ordinal);
            var dark = DarkSetPattern(colour).Match(stylesheet).Index;
            light.ShouldBeGreaterThanOrEqualTo(0, $"{colour} light set");
            light.ShouldBeLessThan(dark, $"{colour}: the light set comes first, the architecture test of ADR 0105 reads the first");
        }
    }

    private static Dictionary<string, string> Neutral()
    {
        var block = NeutralPattern().Match(Stylesheet());
        block.Success.ShouldBeTrue("no html { @variant own-dark { … } } block in the stylesheet");
        return Declarations(block.Groups[1].Value);
    }

    private static Dictionary<string, string> DarkSet(string colour)
    {
        var block = DarkSetPattern(colour).Match(Stylesheet());
        block.Success.ShouldBeTrue($"no dark set for {colour} in the stylesheet");
        return Declarations(block.Groups[1].Value);
    }

    /// <summary>
    /// The colour name a rule of the dark layer gives <paramref name="property"/>: the first rule whose selector starts a
    /// line with <paramref name="selector"/> (a pattern) and opens with <c>@variant own-dark</c>, inside its
    /// <paramref name="part"/> when given (a nested pseudo-element).
    /// </summary>
    private static string DarkToken(string selector, string property, string? part = null)
    {
        var stylesheet = Stylesheet();
        var rule = new Regex($"(?m)^\\s*{selector}[^{{;}}]*\\{{\\s*@variant own-dark\\s*\\{{").Match(stylesheet);
        rule.Success.ShouldBeTrue($"no dark rule for {selector}");
        var from = rule.Index + rule.Length;
        if (part is not null)
        {
            from = stylesheet.IndexOf(part, from, StringComparison.Ordinal);
            from.ShouldBeGreaterThan(0, $"no {part} in the dark rule for {selector}");
        }

        var value = new Regex($"(?<![\\w-]){Regex.Escape(property)}:\\s*var\\((--[a-z0-9-]+)\\)").Match(stylesheet, from);
        value.Success.ShouldBeTrue($"no {property} in the dark rule for {selector}");
        return value.Groups[1].Value;
    }

    private static Regex DarkSetPattern(string colour)
        => new($"\\[data-accent=\"{colour}\"\\]\\s*\\{{\\s*@variant own-dark\\s*\\{{([^}}]*)\\}}");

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
            var value = Byte(hex, at) / 255.0;
            return value <= 0.03928 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Channel(1)) + (0.7152 * Channel(3)) + (0.0722 * Channel(5));
    }

    /// <summary>HSL hue in degrees and saturation, 0 to 1.</summary>
    private static (double Hue, double Saturation) HueAndSaturation(string hex)
    {
        var (r, g, b) = (Byte(hex, 1) / 255.0, Byte(hex, 3) / 255.0, Byte(hex, 5) / 255.0);
        var (max, min) = (Math.Max(r, Math.Max(g, b)), Math.Min(r, Math.Min(g, b)));
        var delta = max - min;
        if (delta == 0)
        {
            return (0, 0);
        }

        var hue = max == r ? 60 * (((g - b) / delta) % 6) : max == g ? 60 * (((b - r) / delta) + 2) : 60 * (((r - g) / delta) + 4);
        return (hue < 0 ? hue + 360 : hue, Saturation(hex));
    }

    /// <summary>HSL saturation, 0 to 1.</summary>
    private static double Saturation(string hex)
    {
        var channels = new[] { Byte(hex, 1), Byte(hex, 3), Byte(hex, 5) }.Select(c => c / 255.0).ToArray();
        var (max, min) = (channels.Max(), channels.Min());
        var lightness = (max + min) / 2;
        return max == min ? 0 : (max - min) / (1 - Math.Abs((2 * lightness) - 1));
    }

    private static int Byte(string hex, int at) => int.Parse(hex.AsSpan(at, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);

    private static string Stylesheet() => File.ReadAllText(Path.Combine(SolutionRoot(), "src", "Presentation", "Salon.Web", "Styles", "app.css")).ReplaceLineEndings("\n");

    private static string SolutionRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Salon.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Salon.slnx not found above " + AppContext.BaseDirectory);
    }

    [GeneratedRegex("@custom-variant own-dark \\{.*?\\n\\}", RegexOptions.Singleline)]
    private static partial Regex VariantPattern();

    [GeneratedRegex("\\bhtml\\s*\\{\\s*@variant own-dark\\s*\\{([^}]*)\\}")]
    private static partial Regex NeutralPattern();

    [GeneratedRegex("(--(?:color|dark)-[a-z0-9-]+)\\s*:\\s*(#[0-9a-fA-F]{6})")]
    private static partial Regex DeclarationPattern();
}