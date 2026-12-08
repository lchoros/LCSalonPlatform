using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Salon.Mobile.Core.Localization;

namespace Salon.Tests.Mobile.Localization;

/// <summary>
/// The MAUI pages name their words as <c>{l:Word Key}</c> (the Core's dictionaries) and <c>{l:AppWord Key}</c>
/// (src/Mobile/Salon.Mobile/Resources/Strings/AppResources*.resx). A key that is in neither would show itself on screen,
/// and XamlC cannot see it, so every key a page names is checked here in en-GB and pl-PL.
/// </summary>
public partial class PageWordsTests
{
    private static readonly string AppFolder = Path.Combine(RepositoryRoot(), "src", "Mobile", "Salon.Mobile");

    [Fact]
    public void Every_core_word_a_page_names_is_a_text_key()
    {
        var keys = typeof(TextKeys).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Select(f => (string)f.GetRawConstantValue()!)
            .ToHashSet(StringComparer.Ordinal);

        var named = Named(WordPattern()).ToList();

        named.ShouldNotBeEmpty();
        named.Where(n => !keys.Contains(n.Key)).Select(n => $"{n.File}: {n.Key}").ShouldBeEmpty();
    }

    [Fact]
    public void Every_app_word_a_page_names_is_in_both_resource_files()
    {
        var english = ResourceNames("AppResources.resx");
        var polish = ResourceNames("AppResources.pl.resx");

        var named = Named(AppWordPattern()).ToList();

        named.ShouldNotBeEmpty();
        named.Where(n => !english.Contains(n.Key)).Select(n => $"{n.File}: {n.Key} (en-GB)").ShouldBeEmpty();
        named.Where(n => !polish.Contains(n.Key)).Select(n => $"{n.File}: {n.Key} (pl-PL)").ShouldBeEmpty();
    }

    [Fact]
    public void Both_resource_files_hold_the_same_words()
    {
        ResourceNames("AppResources.pl.resx").Order(StringComparer.Ordinal).ShouldBe(ResourceNames("AppResources.resx").Order(StringComparer.Ordinal));
    }

    private static IEnumerable<(string File, string Key)> Named(Regex pattern)
    {
        foreach (var file in Directory.EnumerateFiles(AppFolder, "*.xaml", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                || file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            {
                continue;
            }

            foreach (Match match in pattern.Matches(File.ReadAllText(file)))
            {
                yield return (Path.GetFileName(file), match.Groups["key"].Value);
            }
        }
    }

    private static HashSet<string> ResourceNames(string file)
    {
        var document = XDocument.Load(Path.Combine(AppFolder, "Resources", "Strings", file));
        return document.Root!.Elements("data")
            .Where(d => !string.IsNullOrWhiteSpace(d.Element("value")?.Value))
            .Select(d => (string)d.Attribute("name")!)
            .ToHashSet(StringComparer.Ordinal);
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Salon.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Salon.slnx not found above " + AppContext.BaseDirectory);
    }

    [GeneratedRegex(@"\{l:Word\s+(?<key>[^}\s]+)\s*\}")]
    private static partial Regex WordPattern();

    [GeneratedRegex(@"\{l:AppWord\s+(?<key>[^}\s]+)\s*\}")]
    private static partial Regex AppWordPattern();
}