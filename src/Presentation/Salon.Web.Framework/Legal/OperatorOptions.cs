using System.Diagnostics.CodeAnalysis;

namespace Salon.Web.Framework.Legal;

/// <summary>
/// Who runs the platform, section "Operator" (ADR 0174): the name and address its privacy notice, terms and data
/// processing terms are written in. Set only in the server's own settings, never in the repository. Without a name and
/// an email the pages do not exist and nothing links to them.
/// </summary>
public sealed class OperatorOptions
{
    public const string SectionName = "Operator";

    /// <summary>The person or company that answers for the platform.</summary>
    public string? Name { get; set; }

    /// <summary>Where questions about personal details go.</summary>
    public string? Email { get; set; }

    /// <summary>Shown when given.</summary>
    public string? PostalAddress { get; set; }

    [MemberNotNullWhen(true, nameof(Name), nameof(Email))]
    public bool IsComplete => !string.IsNullOrWhiteSpace(Name) && !string.IsNullOrWhiteSpace(Email);
}