using System.Text.RegularExpressions;
using System.Xml.Linq;
using Salon.Api.Contracts.Booking;
using Salon.Mobile.Core.Look;
using Salon.Tests.Mobile.Fakes;

namespace Salon.Tests.Mobile.Look;

/// <summary>
/// The app follows the phone's light or dark setting (ADR 0127): the page's colours and the salon's colour in that
/// setting's shades, changed while the app is open, and every page naming its colours so they can change.
/// </summary>
public partial class PhoneThemeTests
{
    private static readonly string AppFolder = Path.Combine(RepositoryRoot(), "src", "Mobile", "Salon.Mobile");

    [Fact]
    public void A_new_look_is_light_until_the_app_says_what_the_phone_is_set_to()
    {
        var look = new SalonLook(new Harness().Session, new ColourMemoryForThisRun());

        look.Theme.ShouldBe(PhoneTheme.Light);
        look.Page.ShouldBeSameAs(PagePalettes.Light);
        look.Palette.ShouldBeSameAs(BrandPalettes.Purple);
    }

    [Fact]
    public void The_phone_turning_dark_puts_on_the_dark_page_and_the_salons_colour_in_its_dark_shades()
    {
        var memory = new ColourMemoryForThisRun();
        memory.Remember("sage");
        var look = new SalonLook(new Harness().Session, memory);
        var changes = 0;
        look.Changed += (_, _) => changes++;

        look.FollowPhone(PhoneTheme.Dark);

        changes.ShouldBe(1);
        look.Theme.ShouldBe(PhoneTheme.Dark);
        look.Page.ShouldBeSameAs(PagePalettes.Dark);
        look.Palette.ShouldBeSameAs(BrandPalettes.For("sage", PhoneTheme.Dark));
        look.Palette.Name.ShouldBe("sage");
        look.Resources.ShouldContain(new KeyValuePair<string, string>("Page", PagePalettes.Dark.Page));
        look.Resources.ShouldContain(new KeyValuePair<string, string>("Brand", BrandPalettes.Sage.BrandLine));
    }

    [Fact]
    public void The_same_setting_again_changes_nothing_and_light_again_is_the_light_exactly()
    {
        var look = new SalonLook(new Harness().Session, new ColourMemoryForThisRun());
        var changes = 0;
        look.Changed += (_, _) => changes++;

        look.FollowPhone(PhoneTheme.Light);
        changes.ShouldBe(0);

        look.FollowPhone(PhoneTheme.Dark);
        look.FollowPhone(PhoneTheme.Dark);
        look.FollowPhone(PhoneTheme.Light);

        changes.ShouldBe(2);
        look.Page.ShouldBeSameAs(PagePalettes.Light);
        look.Palette.ShouldBeSameAs(BrandPalettes.Purple);
    }

    [Fact]
    public void A_salons_answer_on_a_dark_phone_is_worn_in_its_dark_shades_and_remembered_by_name()
    {
        var app = new Harness();
        var memory = new ColourMemoryForThisRun();
        var look = new SalonLook(app.Session, memory);
        look.FollowPhone(PhoneTheme.Dark);

        app.Session.SetServices(new ServiceList(Sample.Salon() with { ButtonColour = "charcoal" }, []));

        look.Palette.ShouldBeSameAs(BrandPalettes.For("charcoal", PhoneTheme.Dark));
        memory.Recall().ShouldBe("charcoal");
    }

    [Fact]
    public void The_resources_are_the_pages_colours_then_the_salons_under_every_key_once()
    {
        var look = new SalonLook(new Harness().Session, new ColourMemoryForThisRun());

        var keys = look.Resources.Select(r => r.Key).ToList();

        keys.ShouldBeUnique();
        keys.ShouldBe(
        [
            .. PagePalettes.Light.Resources.Select(r => r.Key),
            .. BrandPalettes.Purple.Resources.Select(r => r.Key),
            "ButtonFill", "ButtonFillBusy", "ChosenFill", "ChosenEdge", "ChosenChipFill", "ChosenChipInk", "TickMark",
        ]);
        PagePalettes.Dark.Resources.Select(r => r.Key).ShouldBe(PagePalettes.Light.Resources.Select(r => r.Key));
        look.FollowPhone(PhoneTheme.Dark);
        look.Resources.Select(r => r.Key).ShouldBe(keys);
    }

    /// <summary>In the light a fill is the colour itself, exactly as before ADR 0127, for every colour.</summary>
    [Fact]
    public void In_the_light_the_fills_are_the_colour_itself_and_the_tick_is_white()
    {
        foreach (var light in BrandPalettes.All)
        {
            BrandFills.For(light, PhoneTheme.Light).ShouldBe(new BrandFills(light.Brand, light.BrandStrong, light.Brand, light.Brand, light.BrandSoft, light.BrandDeep, "#FFFFFF"), light.Name);
        }
    }

    [Fact]
    public void On_the_dark_page_the_purples_button_is_matt_and_a_chosen_thing_is_a_deep_purple_with_a_light_edge()
    {
        var dark = BrandPalettes.For("purple", PhoneTheme.Dark);

        BrandFills.For(dark, PhoneTheme.Dark).ShouldBe(new BrandFills("#7064AC", "#685BA7", ChosenFill: "#493C8B", ChosenEdge: "#A19AF3", ChosenChipFill: "#493C8B", ChosenChipInk: "#F8FAFC", TickMark: "#241F6B"));
        dark.OnBrand.ShouldBe("#F8FAFC");
    }

    [Fact]
    public void The_dark_shades_are_the_six_colours_in_the_same_order_and_a_name_the_app_does_not_know_is_the_dark_purple()
    {
        BrandPalettes.AllDark.Select(p => p.Name).ShouldBe(BrandPalettes.All.Select(p => p.Name));
        BrandPalettes.For("teal", PhoneTheme.Dark).ShouldBeSameAs(BrandPalettes.AllDark[0]);
        BrandPalettes.For(null, PhoneTheme.Dark).Name.ShouldBe("purple");
        foreach (var light in BrandPalettes.All)
        {
            BrandPalettes.For(light.Name, PhoneTheme.Light).ShouldBeSameAs(light);
        }
    }

    /// <summary>The dark shades are each colour's own web shades (ADR 0127), not new ones, except the misty wash.</summary>
    [Fact]
    public void The_dark_shades_are_the_colours_own_web_shades_turned_end_for_end()
    {
        foreach (var light in BrandPalettes.All)
        {
            var dark = BrandPalettes.For(light.Name, PhoneTheme.Dark);

            dark.Brand.ShouldBe(light.BrandLine, light.Name);
            dark.BrandStrong.ShouldBe(light.BrandEdge, light.Name);
            dark.BrandSoft.ShouldBe(light.BrandDeep, light.Name);
            dark.BrandDeep.ShouldBe(light.BrandSoft, light.Name);
            dark.BrandEdge.ShouldBe(light.BrandPale, light.Name);
            dark.BrandLine.ShouldBe(light.BrandPale, light.Name);
        }

        BrandPalettes.For("purple", PhoneTheme.Dark).BrandMist.ShouldBe("#1C1944");
    }

    /// <summary>The light look is the one since ADR 0115 and 0122: Colors.xaml starts in it, key for key.</summary>
    [Fact]
    public void The_apps_starting_colours_are_the_light_page_under_every_key_the_phone_setting_replaces()
    {
        var colours = StartingColours();

        foreach (var (key, hex) in PagePalettes.Light.Resources)
        {
            colours.ShouldContainKey(key);
            colours[key].ToUpperInvariant().ShouldBe(hex, key);
        }

        foreach (var (key, hex) in BrandFills.For(BrandPalettes.Purple, PhoneTheme.Light).Resources)
        {
            colours.ShouldContainKey(key);
            colours[key].ToUpperInvariant().ShouldBe(hex, key);
        }

        var worn = new SalonLook(new Harness().Session, new ColourMemoryForThisRun()).Resources.Select(r => r.Key).ToHashSet(StringComparer.Ordinal);
        colours.Keys.Where(k => !worn.Contains(k)).ShouldBeEmpty("a colour in Colors.xaml the phone's setting would not replace");
    }

    /// <summary>The light values themselves, written out: ADR 0127 changes none of them.</summary>
    [Fact]
    public void The_light_page_is_the_one_the_app_had()
    {
        PagePalettes.Light.Resources.Select(r => $"{r.Key} {r.Value}").ShouldBe(
        [
            "Surface #FFFFFF", "Page #FAFAF9", "CardFill #F1F5F9", "Line #E2E8F0", "LineStrong #CBD5E1", "Ink #1E293B",
            "InkSoft #334155", "MutedInk #64748B", "Faint #94A3B8", "Disabled #CBD5E1", "WaitingFill #E2E8F0",
            "WaitingInk #64748B", "CountFill #F5F5F4", "CountInk #57534E", "PaleInk #78716C", "PaleLine #E7E5E4",
            "Danger #B91C1C", "DangerSoft #FEF2F2", "DangerEdge #FCA5A5", "DangerStrike #EF4444",
        ]);
    }

    [Fact]
    public void Every_page_and_style_names_its_colours_as_dynamic_resources_so_they_follow_the_phone()
    {
        var keys = StartingColours().Keys.ToHashSet(StringComparer.Ordinal);
        var found = new List<string>();
        foreach (var file in XamlFiles())
        {
            var name = Path.GetFileName(file);
            foreach (Match match in StaticResource().Matches(File.ReadAllText(file)))
            {
                if (keys.Contains(match.Groups[1].Value))
                {
                    found.Add($"{name}: {match.Value}");
                }
            }
        }

        found.ShouldBeEmpty("a StaticResource is read once, when the page is built, and would keep the light colour");
    }

    /// <summary>
    /// <c>Brand</c> is small ink on the dark page (its light tint); a background filled with it would be a large bright
    /// block (ADR 0127). Buttons and chosen things fill with ButtonFill and ChosenFill.
    /// </summary>
    [Fact]
    public void No_page_or_style_fills_a_background_with_the_ink_colour()
    {
        var found = new List<string>();
        foreach (var file in XamlFiles())
        {
            var name = Path.GetFileName(file);
            found.AddRange(BackgroundOfBrand().Matches(File.ReadAllText(file)).Select(m => $"{name}: {m.Value}"));
        }

        found.ShouldBeEmpty("fill with ButtonFill, ButtonFillBusy or ChosenFill instead");
    }

    /// <summary>
    /// The owner, 2026-12-09: "somehow if something selected like category do darker purple, outline or something that
    /// will look cool". On the dark page a chosen chip, day and time are one treatment: the deep tint, a light edge two
    /// wide, light words. In the light the edge stays one wide, as it was.
    /// </summary>
    [Fact]
    public void A_chosen_chip_day_and_time_wear_one_edge_two_wide_on_the_dark_page_and_one_in_the_light()
    {
        BrandFills.EdgeWidth(PhoneTheme.Light).ShouldBe(1);
        BrandFills.EdgeWidth(PhoneTheme.Dark).ShouldBe(2);
        File.ReadAllText(Path.Combine(AppFolder, "Resources", "Styles", "Colors.xaml")).ShouldContain($"""<x:Double x:Key="{BrandFills.EdgeWidthKey}">1</x:Double>""");

        var chosen = $$"""<Setter Property="StrokeThickness" Value="{DynamicResource {{BrandFills.EdgeWidthKey}}}" />""";
        var time = File.ReadAllText(Path.Combine(AppFolder, "Screens", "TimePage.xaml"));
        var services = File.ReadAllText(Path.Combine(AppFolder, "Screens", "ServicesPage.xaml"));
        time.Split(chosen).Length.ShouldBe(3, "the chosen day and the chosen time");
        services.Split(chosen).Length.ShouldBe(2, "the chosen chip");
        services.ShouldContain("""<Setter Property="Stroke" Value="{DynamicResource ChosenEdge}" />""");
        services.ShouldContain("""<Setter Property="TextColor" Value="{DynamicResource ChosenChipInk}" />""");
    }

    /// <summary>The owner, 2026-12-09: "mix of green and purple does not look good on mobile app".</summary>
    [Fact]
    public void No_booking_screen_wears_green_the_mark_of_a_day_with_times_is_the_salons_colour()
    {
        foreach (var file in XamlFiles())
        {
            File.ReadAllText(file).ShouldNotContain("Free}", customMessage: $"{Path.GetFileName(file)} names the old green key");
        }

        File.ReadAllText(Path.Combine(AppFolder, "Screens", "TimePage.xaml"))
            .ShouldContain("""<BoxView WidthRequest="20" HeightRequest="4" CornerRadius="2" Color="{DynamicResource Brand}" HorizontalOptions="Center">""");
    }

    /// <summary>A fill key no page names would be a fill the dark page decided but never wears (ADR 0127).</summary>
    [Fact]
    public void Every_fill_is_worn_by_a_page_or_style()
    {
        var xaml = string.Concat(XamlFiles().Where(f => !f.EndsWith("Colors.xaml", StringComparison.Ordinal)).Select(File.ReadAllText));
        var tick = File.ReadAllText(Path.Combine(AppFolder, "Look", "SalonColours.cs"));

        foreach (var (key, _) in BrandFills.For(BrandPalettes.Purple, PhoneTheme.Light).Resources)
        {
            (xaml.Contains($"{{DynamicResource {key}}}", StringComparison.Ordinal) || tick.Contains($"nameof(BrandFills.{key})", StringComparison.Ordinal)).ShouldBeTrue($"{key} is worn nowhere");
        }
    }

    [Fact]
    public void No_page_or_style_writes_a_colour_of_its_own()
    {
        var found = new List<string>();
        foreach (var file in XamlFiles())
        {
            var name = Path.GetFileName(file);
            found.AddRange(OwnColour().Matches(File.ReadAllText(file)).Select(m => $"{name}: {m.Value}"));
        }

        found.ShouldBeEmpty("a colour written in a page stays the same in the dark; name a key from Colors.xaml");
    }

    private static Dictionary<string, string> StartingColours()
    {
        return XDocument.Load(Path.Combine(AppFolder, "Resources", "Styles", "Colors.xaml")).Root!
            .Elements()
            .Where(e => e.Name.LocalName == "Color")
            .ToDictionary(e => e.Attributes().Single(a => a.Name.LocalName == "Key").Value, e => e.Value.Trim(), StringComparer.Ordinal);
    }

    private static IEnumerable<string> XamlFiles()
    {
        var bin = $"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}";
        var obj = $"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}";
        return Directory.EnumerateFiles(AppFolder, "*.xaml", SearchOption.AllDirectories)
            .Where(f => !f.Contains(bin, StringComparison.Ordinal) && !f.Contains(obj, StringComparison.Ordinal))
            .Where(f => Path.GetFileName(f) != "Colors.xaml")
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}Platforms{Path.DirectorySeparatorChar}", StringComparison.Ordinal));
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

    [GeneratedRegex("""\{StaticResource\s+(\w+)\}""")]
    private static partial Regex StaticResource();

    /// <summary>A background (attribute or setter) given the brand's ink or its pressed shade.</summary>
    [GeneratedRegex("""(?:BackgroundColor="|Property="BackgroundColor"\s+Value=")\{DynamicResource\s+(?:Brand|BrandStrong)\}""")]
    private static partial Regex BackgroundOfBrand();

    /// <summary>A colour attribute or setter given as "#…" or a named colour other than Transparent.</summary>
    [GeneratedRegex("""(?:(?:Color|Colour|Stroke|Fill|Background|BackgroundColor|TextColor|BorderColor|PlaceholderColor|Disc|Ring)="|Value=")(?:#[0-9A-Fa-f]{3,8}|White|Black|Red|Green|Blue|Gray|Grey)\b""")]
    private static partial Regex OwnColour();
}