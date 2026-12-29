using System.Globalization;
using Salon.Services.Localization;
using Salon.Web.Framework.Legal;

namespace Salon.Web.Features.Legal.ShowLegalPage;

/// <summary>A legal page in the reader's language, ready to show.</summary>
/// <param name="Address">The one address search engines should know the page by.</param>
public sealed record LegalPageViewModel(string Title, string Lead, IReadOnlyList<LegalPagePart> Parts, string Updated, string Address, string Operator, string Email, string? PostalAddress)
{
    public static LegalPageViewModel For(LegalDocument document, OperatorOptions platform, string address, ILocalizationService localizer)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(platform);
        ArgumentNullException.ThrowIfNull(localizer);
        var (name, email) = platform.IsComplete
            ? (platform.Name.Trim(), platform.Email.Trim())
            : throw new InvalidOperationException("A legal page needs the name and email of who runs the platform.");
        var root = $"Legal.{document.Key}";
        return new LegalPageViewModel(
            localizer[$"{root}.Title"],
            localizer[$"{root}.Lead"],
            [.. document.Sections.Select(s => new LegalPagePart(s.Key, localizer[$"{root}.{s.Key}.Title"], Lines(s.Key, s.Before), Lines(s.Key, s.Points), Lines(s.Key, s.After)))],
            localizer.Format("Legal.Updated", document.UpdatedOn.ToString("d", CultureInfo.CurrentCulture)),
            address,
            name,
            email,
            string.IsNullOrWhiteSpace(platform.PostalAddress) ? null : platform.PostalAddress.Trim());

        IReadOnlyList<string> Lines(string section, IReadOnlyList<string>? lines)
            => [.. (lines ?? []).Select(line => localizer.Format($"{root}.{section}.{line}", name, email))];
    }
}

public sealed record LegalPagePart(string Key, string Title, IReadOnlyList<string> Before, IReadOnlyList<string> Points, IReadOnlyList<string> After);