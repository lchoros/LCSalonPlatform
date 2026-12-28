using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using Salon.Core.Identity;
using Salon.Services.Identity;

namespace Salon.Web.Framework.Identity;

/// <summary><see cref="IPasswordService"/> for the salon's own people (ADR 0009), over the hasher clients use too.</summary>
internal sealed class PasswordHasherPasswordService(IOptions<PasswordHasherOptions> options) : IPasswordService
{
    private readonly PasswordHashing _hashing = new(options);

    public string Hash(User user, string password)
    {
        ArgumentNullException.ThrowIfNull(user);
        return _hashing.Hash(password);
    }

    public PasswordVerification Verify(User user, string passwordHash, string password)
    {
        ArgumentNullException.ThrowIfNull(user);
        return _hashing.Verify(passwordHash, password);
    }
}
