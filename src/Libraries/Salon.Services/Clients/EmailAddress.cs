using Salon.Core.Clients;

namespace Salon.Services.Clients;

/// <summary>A client's email: optional, trimmed, lower-cased, shaped like <c>name@domain</c> and no longer than the column (ADR 0011).</summary>
public static class EmailAddress
{
    /// <summary>True with a null <paramref name="email"/> for a blank input; false when the text is not an address.</summary>
    public static bool TryNormalise(string? raw, out string? email)
    {
        email = null;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return true;
        }

        var normalised = raw.Trim().ToLowerInvariant();
        var at = normalised.IndexOf('@', StringComparison.Ordinal);
        if (normalised.Length > Client.EmailMaxLength
            || at <= 0
            || at == normalised.Length - 1
            || normalised.IndexOf('@', at + 1) >= 0
            || normalised.Any(char.IsWhiteSpace))
        {
            return false;
        }

        email = normalised;
        return true;
    }

    /// <summary>
    /// An address with its name hidden for a public page (ADR 0149): the first letter and the domain stay, so the client
    /// recognises it, and the rest is three dots whatever its length, so the page does not give the length away.
    /// </summary>
    public static string Mask(string email)
    {
        ArgumentException.ThrowIfNullOrEmpty(email);
        var at = email.IndexOf('@', StringComparison.Ordinal);
        return at <= 0 ? "•••" : string.Concat(email.AsSpan(0, 1), "•••", email.AsSpan(at));
    }
}