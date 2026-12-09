using System.Text.RegularExpressions;

namespace Salon.Tests.Architecture;

/// <summary>
/// The salon's logo in more places (ADR 0132, follow-up). Every email to a client gets its HTML part from one shared
/// composer, so the logo is added in one place and never per template; the owner's own summary stays as it was. The
/// quiet light plate behind the logo in the back office belongs to the dark look only: the light look is unchanged.
/// </summary>
public partial class SalonLogoPlacesTests
{
    [Fact]
    public void Only_the_shared_composer_and_the_owners_summary_write_an_emails_html_part_from_its_text()
    {
        var services = Path.Combine(SolutionRoot(), "src", "Libraries", "Salon.Services");

        var writers = Directory.GetFiles(services, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(f => File.ReadAllText(f).Contains("EmailBodies.ToHtml(", StringComparison.Ordinal))
            .Select(Path.GetFileName)
            .Order(StringComparer.Ordinal)
            .ToList();

        writers.ShouldBe(["ClientEmailHtml.cs", "DailySummaryService.cs"], "an email to a client goes through IClientEmailHtml, which adds the salon's logo");
    }

    [Fact]
    public void The_logo_plate_is_drawn_in_the_dark_look_only()
    {
        var stylesheet = File.ReadAllText(Path.Combine(SolutionRoot(), "src", "Presentation", "Salon.Web", "Styles", "app.css")).ReplaceLineEndings("\n");

        var rules = PlateRulePattern().Matches(stylesheet);
        rules.Count.ShouldBe(1, "one small rule set for the plate");
        rules[0].Groups["body"].Value.Trim().ShouldStartWith("@variant own-dark {", customMessage: "the light look draws nothing behind the logo");
        PlateRulePattern().Replace(stylesheet, string.Empty).ShouldNotContain("salon-logo-plate");
    }

    private static string SolutionRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Salon.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Salon.slnx not found above " + AppContext.BaseDirectory);
    }

    [GeneratedRegex("\\.salon-logo-plate\\s*\\{(?<body>(?:[^{}]|\\{[^{}]*\\})*)\\}")]
    private static partial Regex PlateRulePattern();
}