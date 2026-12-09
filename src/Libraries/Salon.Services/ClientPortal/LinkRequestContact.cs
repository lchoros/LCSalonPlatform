using Salon.Services.Clients;

namespace Salon.Services.ClientPortal;

/// <summary>
/// What a client typed to ask for their link (ADR 0113): an email address when it has an "@", otherwise a mobile number
/// read for the salon's country. Says only whether the text can be read, never whether anybody has it.
/// </summary>
public static class LinkRequestContact
{
    /// <summary>True when <paramref name="typed"/> is a readable email address or number; exactly one of the outs is set then.</summary>
    public static bool TryRead(string? typed, string? currencyHint, out string? email, out string? phone)
    {
        email = null;
        phone = null;
        var text = typed?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        if (text.Contains('@', StringComparison.Ordinal))
        {
            return EmailAddress.TryNormalise(text, out email) && email is not null;
        }

        return PhoneNumber.TryNormalise(text, currencyHint, out phone) && phone is not null;
    }
}