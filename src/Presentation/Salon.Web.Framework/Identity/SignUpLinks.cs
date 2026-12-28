using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;

namespace Salon.Web.Framework.Identity;

/// <summary>
/// The link that proves an email address before a salon is made for it (ADR 0169). It holds the address and the end of
/// its life, sealed with the site's own keys: nothing is stored, because before the salon exists there is nothing to
/// store it with and nothing in it to take back.
/// </summary>
public interface ISignUpLinks
{
    /// <summary>The secret part of a link for this address, good for <see cref="SignUpLinks.Lifetime"/>.</summary>
    string Create(string email);

    /// <summary>The address the link was sent to; null when it is not ours, was changed or is too old.</summary>
    string? ReadEmail(string? token);
}

public sealed class SignUpLinks(IDataProtectionProvider provider) : ISignUpLinks
{
    /// <summary>As long as a link for a forgotten password: long enough to find the email and fill in a short form.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(1);

    private const string Purpose = "Salon.Identity.SignUpLink.v1";

    private readonly ITimeLimitedDataProtector _protector = provider.CreateProtector(Purpose).ToTimeLimitedDataProtector();

    public string Create(string email)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(email);
        return _protector.Protect(email, Lifetime);
    }

    public string? ReadEmail(string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        try
        {
            return _protector.Unprotect(token);
        }
        catch (CryptographicException)
        {
            // Made up, changed, too old, or from before the site's keys were replaced.
            return null;
        }
    }
}