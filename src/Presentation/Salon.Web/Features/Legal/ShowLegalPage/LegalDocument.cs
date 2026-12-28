using NodaTime;
using Salon.Web.Framework.Legal;

namespace Salon.Web.Features.Legal.ShowLegalPage;

/// <summary>
/// The order of a legal page's texts (ADR 0174); the words are the resources <c>Legal.{Key}.{Section}.{Line}</c>.
/// Each statement about the product is true of the code: whoever changes what is kept, sent or set changes the text too.
/// </summary>
public sealed record LegalDocument(string Key, string Path, LocalDate UpdatedOn, IReadOnlyList<LegalSection> Sections)
{
    public static LegalDocument Privacy { get; } = new("Privacy", LegalPageDefaults.PrivacyPath, LegalPageDefaults.PrivacyDate,
    [
        new("Who", ["Runs"], ["Account", "Salon"]),
        new("What", [], ["Opening", "Password", "Login", "Team", "Messages"]),
        new("Why", [], ["Account", "Emails", "Safe"], ["NoAdverts"]),
        new("Google", ["Offered", "Given", "Use", "Learns", "Policy"]),
        new("Cookies", ["Only"], ["Form", "Notice", "Team", "Client", "Booking", "Returning"]),
        new("Helpers", ["Lead"], ["Hosting", "Network", "Email", "Text", "Google"], ["Abroad"]),
        new("HowLong", [], ["Link", "Codes", "Account", "Leaving", "Backups"]),
        new("Rights", ["Lead"], ["Copy", "Correct", "Delete", "Limit", "Move"], ["Ask", "Client", "Complain"]),
    ]);

    public static LegalDocument Terms { get; } = new("Terms", LegalPageDefaults.TermsPath, LegalPageDefaults.TermsDate,
    [
        new("Who", ["Between"]),
        new("Service", ["What", "NoMarketplace", "Changes"]),
        new("Price", ["Flat", "Free"]),
        new("Data", ["Owns", "Files", "Health", "Processing"]),
        new("You", ["Lead"], ["Correct", "Passwords", "Clients", "Messages", "Others"]),
        new("Leaving", ["You", "Us"]),
        new("Changes", ["Tell", "Law"]),
    ]);

    public static LegalDocument DataProcessing { get; } = new("DataProcessing", LegalPageDefaults.DataProcessingPath, LegalPageDefaults.DataProcessingDate,
    [
        new("Who", ["Roles", "HowLong"]),
        new("What", ["Purpose", "People"], ["Contact", "Visits", "Health", "Team"], ["NoCards"]),
        new("Promise", [], ["Instructions", "Unlawful", "Secret", "Rights", "Breach", "Assess", "Proof"]),
        new("Safety", ["Lead"], ["Apart", "Health", "Passwords", "Roles", "Lock"], ["NotPerfect"]),
        new("Helpers", ["Agree", "Tell", "Abroad"]),
        new("End", ["Files", "Delete", "Backups"]),
    ]);
}

/// <param name="Before">Paragraphs above the list.</param>
/// <param name="Points">The list; none by default.</param>
/// <param name="After">Paragraphs below it.</param>
public sealed record LegalSection(string Key, IReadOnlyList<string> Before, IReadOnlyList<string>? Points = null, IReadOnlyList<string>? After = null);