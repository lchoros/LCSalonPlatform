using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NodaTime;
using Salon.Core.Identity;
using Salon.Data;

namespace Salon.Services.Identity;

/// <summary>"Forgot password?" for a salon's staff (ADR 0145) and the page an invitation opens (ADR 0148), in the current salon only.</summary>
public interface IPasswordResetService
{
    /// <summary>The page a link leads to, on the salon's own address.</summary>
    public const string ResetPath = "/account/reset-password";

    /// <summary>
    /// Emails a reset link to the active login of this salon with <paramref name="email"/>. Says nothing either way and
    /// never throws for a missing login, a limit reached or a mail server that is down: the page answers the same.
    /// </summary>
    Task RequestAsync(string? email, CancellationToken cancellationToken = default);

    /// <summary>What the link is for when it would set a password now, else null. Opening the page uses nothing.</summary>
    Task<StaffLoginLinkPurpose?> FindPurposeAsync(string? token, CancellationToken cancellationToken = default);

    /// <summary>
    /// Sets the password through the link and spends it, ends a lockout and signs the login out everywhere. False when
    /// the link does not work here (unknown, another salon's, used, taken back, expired, or an invitation to a login used
    /// since). The password must already meet the rules; the user service checks them again.
    /// </summary>
    Task<bool> ResetAsync(string? token, string password, CancellationToken cancellationToken = default);
}

internal sealed class PasswordResetService(
    SalonDbContext db,
    IUserService users,
    StaffLinkMailer mailer,
    IClock clock,
    ILogger<PasswordResetService> logger) : IPasswordResetService
{
    public async Task RequestAsync(string? email, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return;
        }

        var tenant = await mailer.TenantAsync(cancellationToken).ConfigureAwait(false);
        var user = await users.FindByEmailAsync(email.Trim(), cancellationToken).ConfigureAwait(false);
        if (user is not { IsActive: true })
        {
            logger.LogInformation("Password reset asked for at tenant {TenantId}: no active login with that email", tenant.Id);
            return;
        }

        var now = clock.GetCurrentInstant();
        var sentLately = await db.StaffLoginLinks.CountAsync(
            l => l.UserId == user.Id && l.Purpose == StaffLoginLinkPurpose.Reset && l.CreatedAt > now - StaffLoginLinkRules.ResetWindow,
            cancellationToken).ConfigureAwait(false);
        if (sentLately >= StaffLoginLinkRules.MaxResetsPerWindow)
        {
            logger.LogWarning("Password reset for user {UserId} of tenant {TenantId} not sent: {Count} links in the last hour", user.Id, tenant.Id, sentLately);
            return;
        }

        // A newer link takes back the open ones: only the latest email works.
        await TakeBackOpenResetsAsync(user.Id, now, cancellationToken).ConfigureAwait(false);
        var token = StaffLoginLinkRules.GenerateToken();
        var link = StaffLoginLinkRules.NewReset(tenant.Id, user.Id, StaffLoginLinkRules.Hash(token), now);
        db.StaffLoginLinks.Add(link);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            await mailer.SendAsync("Identity.Reset.Email", user.Email, tenant, token, cancellationToken).ConfigureAwait(false);
            logger.LogInformation("Password reset link {LinkId} emailed to user {UserId} of tenant {TenantId}", link.Id, user.Id, tenant.Id);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The page answers the same; the developer sees why in the log.
            logger.LogError(ex, "Password reset link {LinkId} for user {UserId} of tenant {TenantId} could not be emailed", link.Id, user.Id, tenant.Id);
        }
    }

    public async Task<StaffLoginLinkPurpose?> FindPurposeAsync(string? token, CancellationToken cancellationToken = default)
        => (await FindWorkingAsync(token, cancellationToken).ConfigureAwait(false))?.Purpose;

    public async Task<bool> ResetAsync(string? token, string password, CancellationToken cancellationToken = default)
    {
        var link = await FindWorkingAsync(token, cancellationToken).ConfigureAwait(false);
        if (link is null)
        {
            return false;
        }

        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == link.UserId && u.IsActive, cancellationToken).ConfigureAwait(false);
        if (user is null)
        {
            logger.LogInformation("Password reset link {LinkId} refused: its login is turned off", link.Id);
            return false;
        }

        // One save: the new password, a new security stamp, which ends every session of this login (ADR 0009), and every
        // open link of it spent, this one too. A password the user service refuses throws here, and nothing is saved.
        user.FailedLoginCount = 0;
        user.LockedOutUntil = null;
        await users.SetPasswordAsync(user.Id, password, cancellationToken).ConfigureAwait(false);
        logger.LogInformation("Password of user {UserId} of tenant {TenantId} set through link {LinkId}", user.Id, link.TenantId, link.Id);
        return true;
    }

    /// <summary>Found by its hash through the salon's filter: another salon's link does not exist here.</summary>
    private async Task<StaffLoginLink?> FindWorkingAsync(string? token, CancellationToken cancellationToken)
    {
        if (!StaffLoginLinkRules.LooksValid(token))
        {
            return null;
        }

        var hash = StaffLoginLinkRules.Hash(token!);
        var link = await db.StaffLoginLinks.FirstOrDefaultAsync(l => l.TokenHash == hash, cancellationToken).ConfigureAwait(false);
        if (link is null || !StaffLoginLinkRules.Works(link, clock.GetCurrentInstant()))
        {
            return null;
        }

        // An invitation is dead once its login was used, whoever used it (ADR 0148).
        return link.Purpose != StaffLoginLinkPurpose.Invitation
            || (await users.FindByIdAsync(link.UserId, cancellationToken).ConfigureAwait(false) is { } user && StaffLoginLinkRules.CanBeInvited(user))
            ? link
            : null;
    }

    private async Task TakeBackOpenResetsAsync(Guid userId, Instant now, CancellationToken cancellationToken)
    {
        var open = await db.StaffLoginLinks
            .Where(l => l.UserId == userId && l.Purpose == StaffLoginLinkPurpose.Reset && l.UsedAt == null)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        foreach (var link in open)
        {
            link.UsedAt = now;
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }
}