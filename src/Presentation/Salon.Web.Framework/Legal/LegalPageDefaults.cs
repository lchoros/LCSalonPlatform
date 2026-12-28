using NodaTime;

namespace Salon.Web.Framework.Legal;

/// <summary>
/// Where the platform's own legal pages are and which version of each is in force (ADR 0174). Whoever changes a text
/// (resources <c>Legal.*</c>) moves its date: the page shows it, and a new salon keeps the ones it agreed to.
/// </summary>
public static class LegalPageDefaults
{
    public const string PrivacyPath = "/privacy";

    public const string TermsPath = "/terms";

    public const string DataProcessingPath = "/data-processing";

    public static LocalDate PrivacyDate { get; } = new(2026, 12, 28);

    public static LocalDate TermsDate { get; } = new(2026, 12, 28);

    public static LocalDate DataProcessingDate { get; } = new(2026, 12, 28);
}