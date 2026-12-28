namespace Salon.Core.Settings;

/// <summary>
/// Which version of the platform's terms was in force when the salon was opened (ADR 0174), as ISO dates. Written once,
/// by the sign-up; empty for a salon opened before the terms were published. Nothing in the product reads it.
/// </summary>
public sealed class SignUpTermsSettings : ISettings
{
    public string? TermsOf { get; set; }

    public string? DataProcessingOf { get; set; }
}