using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Salon.Mobile.Core.Look;

namespace Salon.Tests.Mobile.Look;

/// <summary>
/// The owner, 2026-12-09: "on mobile app sometimes fonts are way too big on services". The service list at the web's
/// scale, on the app's one type scale (ADR 0115, ADR 0134).
/// </summary>
public partial class ServiceListTypeTests
{
    private static readonly XNamespace Maui = "http://schemas.microsoft.com/dotnet/2021/maui";

    private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2009/xaml";

    private static readonly string AppFolder = Path.Combine(RepositoryRoot(), "src", "Mobile", "Salon.Mobile");

    private static readonly XDocument Styles = XDocument.Load(Path.Combine(AppFolder, "Resources", "Styles", "Styles.xaml"));

    private static readonly string ServicesPage = File.ReadAllText(Path.Combine(AppFolder, "Screens", "ServicesPage.xaml"));

    [Fact]
    public void The_pages_name_the_steps_of_the_one_scale()
    {
        var steps = Steps();

        steps.ShouldBe(new Dictionary<string, double>
        {
            ["TextTitle"] = TypeScale.Title,
            ["TextHeading"] = TypeScale.Heading,
            ["TextBody"] = TypeScale.Body,
            ["TextLabel"] = TypeScale.Label,
            ["TextSmall"] = TypeScale.Small,
            ["TextMark"] = TypeScale.Mark,
        });
        TypeScale.Steps.ToArray().ShouldBe(TypeScale.Steps.OrderByDescending(s => s).ToArray(), "largest first");
    }

    [Theory]
    [InlineData("Title", TypeScale.Title)]
    [InlineData("Heading", TypeScale.Heading)]
    [InlineData("Strong", TypeScale.Body)]
    [InlineData("Body", TypeScale.Body)]
    [InlineData("Muted", TypeScale.Label)]
    [InlineData("Small", TypeScale.Small)]
    [InlineData("RowName", TypeScale.ServiceRow.Name)]
    [InlineData("RowPrice", TypeScale.ServiceRow.Price)]
    [InlineData("BookTagText", TypeScale.ServiceRow.Book)]
    [InlineData("ChipLabel", TypeScale.ServiceRow.Chip)]
    [InlineData("ChipCount", TypeScale.ServiceRow.ChipCount)]
    [InlineData("ServiceDotLetter", TypeScale.Mark)]
    public void Each_text_style_is_a_step_of_the_scale(string style, double size)
    {
        Size(style).ShouldBe(size);
        TypeScale.Steps.ShouldContain(size);
    }

    /// <summary>The web's row: name and price both <c>text-sm</c>; the price is not the louder of the two.</summary>
    [Fact]
    public void A_rows_name_and_price_are_the_same_size_and_weight_and_the_length_a_step_under()
    {
        Size("RowName").ShouldBe(Size("RowPrice"));
        Setter("RowName", "FontFamily").ShouldBe(Setter("RowPrice", "FontFamily"));
        Setter("RowName", "FontAttributes").ShouldBe(Setter("RowPrice", "FontAttributes"));
        Size("Small").ShouldBeLessThan(Size("RowName"));
        TypeScale.ServiceRow.Length.ShouldBe(TypeScale.ServiceRow.Description);
    }

    /// <summary>
    /// At a large text size the name wraps and then ends in "…"; the price and the length keep a column of their own at
    /// the right, bounded so that a long price breaks at its space rather than squeezing the name to a letter a line;
    /// the Book tag grows with its words rather than cutting them.
    /// </summary>
    [Fact]
    public void At_large_text_a_long_name_takes_two_lines_and_the_figures_break_rather_than_squeeze_it()
    {
        Setter("RowName", "MaxLines").ShouldBe(TypeScale.ServiceRow.NameLines.ToString(CultureInfo.InvariantCulture));
        Setter("RowName", "LineBreakMode").ShouldBe("TailTruncation");
        Setter("RowPrice", "LineBreakMode").ShouldBe("WordWrap");
        Setter("RowPrice", "HorizontalTextAlignment").ShouldBe("End");
        double.Parse(Setter("RowFigures", "MaximumWidthRequest")!, CultureInfo.InvariantCulture).ShouldBe(TypeScale.ServiceRow.FiguresWidth);
        Regex.Count(ServicesPage, """<VerticalStackLayout Grid.Column="\d" Style="\{StaticResource RowFigures\}">""").ShouldBe(2, "a service's figures and an option's");
        Setter("BookTag", "HeightRequest").ShouldBeNull("a fixed height would cut the word at a large text size");
        Setter("BookTag", "MinimumHeightRequest").ShouldBe("32");
    }

    [Fact]
    public void The_service_list_writes_no_size_of_its_own()
    {
        LiteralSize().Matches(ServicesPage).Select(m => m.Value).ShouldBeEmpty("sizes come from the scale's steps or a style");
    }

    [Fact]
    public void The_rows_wear_the_row_styles()
    {
        ServicesPage.ShouldContain("""<Label Text="{Binding Name}" Style="{StaticResource RowName}" />""");
        ServicesPage.ShouldContain("""<Label Text="{Binding Label}" Style="{StaticResource RowName}" VerticalOptions="Center" />""");
        Regex.Count(ServicesPage, """<Label Text="\{Binding PriceText\}" Style="\{StaticResource RowPrice\}" />""").ShouldBe(2, "a service's price and an option's");
        Regex.Count(ServicesPage, """<Label Text="\{Binding DurationText\}" Style="\{StaticResource Small\}" HorizontalTextAlignment="End" />""").ShouldBe(2);
        ServicesPage.ShouldContain("""<Label Text="{Binding Description}" Style="{StaticResource Small}" MaxLines="2" LineBreakMode="TailTruncation" VerticalOptions="Center" />""");
    }

    private static Dictionary<string, double> Steps()
    {
        return Styles.Root!.Elements(X + "Double")
            .Where(e => ((string?)e.Attribute(X + "Key"))?.StartsWith("Text", StringComparison.Ordinal) == true)
            .ToDictionary(e => (string)e.Attribute(X + "Key")!, e => double.Parse(e.Value, CultureInfo.InvariantCulture));
    }

    private static double Size(string style)
    {
        var value = Setter(style, "FontSize") ?? throw new ShouldAssertException($"{style} has no size");
        var step = StepName().Match(value);
        return step.Success ? Steps()[step.Groups[1].Value] : double.Parse(value, CultureInfo.InvariantCulture);
    }

    private static string? Setter(string style, string property)
    {
        var element = Styles.Root!.Elements(Maui + "Style").SingleOrDefault(s => (string?)s.Attribute(X + "Key") == style)
            ?? throw new ShouldAssertException($"no style {style}");
        var setter = element.Elements(Maui + "Setter").SingleOrDefault(s => (string?)s.Attribute("Property") == property);
        if (setter is not null)
        {
            return (string?)setter.Attribute("Value");
        }

        var basedOn = (string?)element.Attribute("BasedOn");
        return basedOn is null ? null : Setter(BasedOn().Match(basedOn).Groups[1].Value, property);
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

    [GeneratedRegex("FontSize=\"\\d[\\d.]*\"|Property=\"FontSize\"\\s+Value=\"\\d[\\d.]*\"")]
    private static partial Regex LiteralSize();

    [GeneratedRegex("""^\{StaticResource\s+(Text\w+)\}$""")]
    private static partial Regex StepName();

    [GeneratedRegex("""^\{StaticResource\s+(\w+)\}$""")]
    private static partial Regex BasedOn();
}