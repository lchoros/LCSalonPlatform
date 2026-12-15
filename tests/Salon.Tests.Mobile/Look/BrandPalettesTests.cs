using System.Text.RegularExpressions;
using System.Xml.Linq;
using Salon.Mobile.Core.Look;

namespace Salon.Tests.Mobile.Look;

/// <summary>
/// The app's copy of the web's button colours (ADR 0105, 0122). The mobile Core never references the web, so the six
/// names are written out here by hand; the web's stylesheet is read as text to check the shades are the same.
/// </summary>
public partial class BrandPalettesTests
{
    private static readonly string AppFolder = Path.Combine(RepositoryRoot(), "src", "Mobile", "Salon.Mobile");

    private static readonly string WebStylesheet = Path.Combine(RepositoryRoot(), "src", "Presentation", "Salon.Web", "Styles", "app.css");

    [Fact]
    public void The_six_colours_the_web_offers_each_have_a_palette_in_the_webs_order()
    {
        // ButtonColours.All in Salon.Core.Settings.LookSettings; a seventh needs both places (ADR 0122).
        BrandPalettes.All.Select(p => p.Name).ShouldBe(["purple", "lavender", "sage", "blue", "rose", "charcoal"]);
        BrandPalettes.DefaultName.ShouldBe("purple");
    }

    [Theory]
    [InlineData("sage", "#406D59")]
    [InlineData("charcoal", "#3B4049")]
    [InlineData("purple", "#5B3FE0")]
    public void A_name_gives_its_own_shades(string name, string brand)
    {
        var palette = BrandPalettes.For(name);

        palette.Name.ShouldBe(name);
        palette.Brand.ShouldBe(brand);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("teal")]
    [InlineData("Sage")]
    public void No_name_or_a_name_the_app_does_not_know_is_the_purple(string? name)
    {
        BrandPalettes.For(name).ShouldBeSameAs(BrandPalettes.Purple);
    }

    [Fact]
    public void Every_shade_is_the_one_in_the_webs_stylesheet()
    {
        var web = WebAccents();

        web.Keys.Order(StringComparer.Ordinal).ShouldBe(BrandPalettes.All.Select(p => p.Name).Order(StringComparer.Ordinal), "a [data-accent] block on the web without a palette in the app, or the other way round");
        foreach (var palette in BrandPalettes.All)
        {
            var shades = web[palette.Name];
            var ours = new Dictionary<string, string>
            {
                [string.Empty] = palette.Brand,
                ["strong"] = palette.BrandStrong,
                ["bright"] = palette.BrandBright,
                ["deep"] = palette.BrandDeep,
                ["line"] = palette.BrandLine,
                ["edge"] = palette.BrandEdge,
                ["soft"] = palette.BrandSoft,
                ["mist"] = palette.BrandMist,
                ["pale"] = palette.BrandPale,
            };
            shades.Keys.Order(StringComparer.Ordinal).ShouldBe(ours.Keys.Order(StringComparer.Ordinal), palette.Name);
            foreach (var (shade, hex) in ours)
            {
                hex.ShouldBe(shades[shade].ToUpperInvariant(), $"{palette.Name} --color-brand{(shade.Length == 0 ? string.Empty : "-" + shade)}");
            }
        }
    }

    [Fact]
    public void The_apps_starting_colours_are_the_purple_palette_under_every_key_it_replaces()
    {
        var colours = XDocument.Load(Path.Combine(AppFolder, "Resources", "Styles", "Colors.xaml")).Root!
            .Elements()
            .Where(e => e.Name.LocalName == "Color")
            .ToDictionary(e => e.Attributes().Single(a => a.Name.LocalName == "Key").Value, e => e.Value.Trim(), StringComparer.Ordinal);

        foreach (var (key, hex) in BrandPalettes.Purple.Resources)
        {
            colours.ShouldContainKey(key);
            colours[key].ToUpperInvariant().ShouldBe(hex, key);
        }

        colours.Keys.Where(k => k.StartsWith("Brand", StringComparison.Ordinal)).Order(StringComparer.Ordinal)
            .ShouldBe(BrandPalettes.Purple.Resources.Select(r => r.Key).Where(k => k.StartsWith("Brand", StringComparison.Ordinal)).Order(StringComparer.Ordinal), "a brand key the salon's colour would not replace");
    }

    [Fact]
    public void Every_page_and_style_names_the_brand_as_a_dynamic_resource_so_it_follows_the_salon()
    {
        var keys = BrandPalettes.Purple.Resources.Select(r => r.Key).ToHashSet(StringComparer.Ordinal);
        var found = new List<string>();
        var dynamicNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(AppFolder, "*.xaml", SearchOption.AllDirectories).Where(IsSource))
        {
            var name = Path.GetFileName(file);
            if (name == "Colors.xaml")
            {
                continue;
            }

            var text = File.ReadAllText(file);
            found.AddRange(StaticBrand().Matches(text).Select(m => $"{name}: {m.Value}"));
            foreach (Match match in DynamicResource().Matches(text))
            {
                dynamicNames.Add(match.Groups[1].Value);
            }
        }

        found.ShouldBeEmpty("a StaticResource is read once, when the page is built, and would stay purple");
        dynamicNames.Where(n => n.StartsWith("Brand", StringComparison.Ordinal) || n == "OnBrand").Where(n => !keys.Contains(n)).ShouldBeEmpty();
        dynamicNames.ShouldContain("Brand");
        dynamicNames.ShouldContain("OnBrand");
    }

    /// <summary>Each <c>[data-accent="name"] { --color-brand-x: #hex; … }</c> block of the web's stylesheet, by name and shade.</summary>
    private static Dictionary<string, Dictionary<string, string>> WebAccents()
    {
        var css = File.ReadAllText(WebStylesheet);
        var accents = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        foreach (Match block in AccentBlock().Matches(css))
        {
            // The light set, which comes first in the file. The back office's dark look (ADR 0128) names each colour
            // again further down with its dark shades; the app has its own dark palettes (ADR 0127), not held to those.
            accents.TryAdd(block.Groups["name"].Value, BrandShade().Matches(block.Groups["body"].Value)
                .ToDictionary(m => m.Groups["shade"].Value, m => m.Groups["hex"].Value, StringComparer.Ordinal));
        }

        accents.ShouldNotBeEmpty("the web's stylesheet has no [data-accent] blocks to compare with");
        return accents;
    }

    private static bool IsSource(string file)
    {
        var bin = $"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}";
        var obj = $"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}";
        return !file.Contains(bin, StringComparison.Ordinal) && !file.Contains(obj, StringComparison.Ordinal);
    }

    private static string RepositoryRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "Salon.slnx")))
        {
            folder = folder.Parent;
        }

        return folder?.FullName ?? throw new DirectoryNotFoundException("Salon.slnx not found above the test's folder.");
    }

    [GeneratedRegex("""\[data-accent="(?<name>[a-z]+)"\]\s*\{(?<body>[^}]*)\}""")]
    private static partial Regex AccentBlock();

    [GeneratedRegex("""--color-brand-?(?<shade>[a-z]*):\s*(?<hex>#[0-9a-fA-F]{6})""")]
    private static partial Regex BrandShade();

    [GeneratedRegex("""\{StaticResource\s+(Brand\w*|OnBrand)\}""")]
    private static partial Regex StaticBrand();

    [GeneratedRegex("""\{DynamicResource\s+(\w+)\}""")]
    private static partial Regex DynamicResource();
}