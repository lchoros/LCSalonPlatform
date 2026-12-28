using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NodaTime;
using Salon.Core.Identity;
using Salon.Data;
using Salon.Services.Clients;
using Salon.Services.Identity;

namespace Salon.Services.ClientPortal;

/// <summary>
/// A client signs in with the address on their card and a password (ADR 0159). A wrong address, a wrong password and a
/// locked password get the same answer in the same time, so the page never tells who is a client here. Log lines carry
/// ids only.
/// </summary>
public interface IClientLoginService
{
    /// <summary>
    /// Checks the pair. A wrong password is counted, so the caller must commit whatever the answer:
    /// <see cref="LockoutPolicy.MaxFailedAttempts"/> of them stop every password for <see cref="LockoutPolicy.LockoutDuration"/>.
    /// </summary>
    Task<ClientLoginAttempt> SignInAsync(string? email, string? password, CancellationToken cancellationToken = default);
}

/// <param name="ClientId">The card to sign in; null when the pair was refused.</param>
/// <param name="NeedsPhone">The password was right, but the card has lost its mobile number and cannot hold a sign-in (ADR 0102).</param>
public sealed record ClientLoginAttempt(Guid? ClientId, bool NeedsPhone = false)
{
    public static ClientLoginAttempt Refused { get; } = new((Guid?)null);
}

internal sealed class ClientLoginService(SalonDbContext db, IPasswordHashing passwords, IClock clock, ILogger<ClientLoginService> logger) : IClientLoginService
{
    // Hashed once per process: a try for an address without a password still pays for one check.
    private static string? _decoyHash;

    public async Task<ClientLoginAttempt> SignInAsync(string? email, string? password, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(password) || password.Length > ClientPasswordRules.MaxLength || !EmailAddress.TryNormalise(email, out var address) || address is null)
        {
            return ClientLoginAttempt.Refused;
        }

        var login = await db.ClientLogins.AsNoTracking()
            .Join(
                db.Clients.Where(c => c.Email == address && c.ErasedAt == null && c.MergedIntoClientId == null),
                l => l.ClientId,
                c => c.Id,
                (l, c) => new { l.Id, l.ClientId, l.PasswordHash, HasPhone = c.Phone != null })
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (login is null)
        {
            PayForNothing(password);
            return ClientLoginAttempt.Refused;
        }

        // The try is counted before the password is looked at, in one statement: a hundred guesses sent at once still
        // get only as many as the rule allows.
        var now = clock.GetCurrentInstant();
        var lockedUntil = now + LockoutPolicy.LockoutDuration;
        // The hash too: a password changed this very moment is not checked, or written back, with the old one.
        var row = db.ClientLogins.Where(l => l.Id == login.Id && l.PasswordHash == login.PasswordHash);
        var counted = await row
            .Where(l => l.LockedOutUntil == null || l.LockedOutUntil <= now)
            .ExecuteUpdateAsync(
                s => s.SetProperty(l => l.LockedOutUntil, l => l.FailedCount + 1 >= LockoutPolicy.MaxFailedAttempts ? lockedUntil : l.LockedOutUntil)
                    .SetProperty(l => l.FailedCount, l => l.FailedCount + 1 >= LockoutPolicy.MaxFailedAttempts ? 0 : l.FailedCount + 1),
                cancellationToken)
            .ConfigureAwait(false);
        if (counted == 0)
        {
            PayForNothing(password);
            logger.LogWarning("Password sign-in of client {ClientId} refused: locked", login.ClientId);
            return ClientLoginAttempt.Refused;
        }

        var verification = passwords.Verify(login.PasswordHash, password);
        if (!verification.Succeeded)
        {
            logger.LogInformation("Password sign-in of client {ClientId} refused", login.ClientId);
            return ClientLoginAttempt.Refused;
        }

        var hash = verification.NeedsRehash ? passwords.Hash(password) : login.PasswordHash;
        await row
            .ExecuteUpdateAsync(
                s => s.SetProperty(l => l.FailedCount, 0).SetProperty(l => l.LockedOutUntil, (Instant?)null).SetProperty(l => l.PasswordHash, hash),
                cancellationToken)
            .ConfigureAwait(false);
        logger.LogInformation("Client {ClientId} signed in with a password", login.ClientId);
        return new ClientLoginAttempt(login.ClientId, !login.HasPhone);
    }

    private void PayForNothing(string password)
    {
        _decoyHash ??= passwords.Hash(Guid.NewGuid().ToString("N"));
        passwords.Verify(_decoyHash, password);
    }
}
