using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using Salon.Services.Identity;

namespace Salon.Web.Framework.Identity;

/// <summary>
/// The framework's <see cref="PasswordHasher{TUser}"/> (ADR 0009): PBKDF2-HMAC-SHA512 with a random salt and, in .NET 10,
/// 100 000 iterations. It never looks at the user it is given, so none is made up. Stateless: one instance serves the host.
/// </summary>
internal sealed class PasswordHashing(IOptions<PasswordHasherOptions> options) : IPasswordHashing
{
    private static readonly object Nobody = new();

    private readonly PasswordHasher<object> _hasher = new(options);

    public string Hash(string password)
    {
        ArgumentException.ThrowIfNullOrEmpty(password);
        return _hasher.HashPassword(Nobody, password);
    }

    public PasswordVerification Verify(string passwordHash, string password)
    {
        if (string.IsNullOrEmpty(passwordHash) || string.IsNullOrEmpty(password))
        {
            return PasswordVerification.Failed;
        }

        try
        {
            return _hasher.VerifyHashedPassword(Nobody, passwordHash, password) switch
            {
                PasswordVerificationResult.Success => PasswordVerification.Success,
                PasswordVerificationResult.SuccessRehashNeeded => PasswordVerification.SuccessRehashNeeded,
                _ => PasswordVerification.Failed,
            };
        }
        catch (FormatException)
        {
            // A stored value that is not a hash at all (corrupt row, manual edit) is a failed check, not a server error.
            return PasswordVerification.Failed;
        }
    }
}
