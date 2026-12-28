namespace Salon.Services.Identity;

/// <summary>
/// One way to hash and check a password, whoever it belongs to: <see cref="IPasswordService"/> uses it for the salon's
/// own people and <c>IClientLoginService</c> for clients (ADR 0159). It lives in Salon.Web.Framework for the same reason.
/// </summary>
public interface IPasswordHashing
{
    string Hash(string password);

    /// <summary>False for an empty password and for a stored value that is no hash.</summary>
    PasswordVerification Verify(string passwordHash, string password);
}
