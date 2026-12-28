using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NodaTime;
using Salon.Core.Identity;
using Salon.Data;
using Salon.Services.Localization;

namespace Salon.Services.Identity;

/// <summary>
/// Invites a person to their login by email (ADR 0148), in the current salon only. The link opens the page of
/// <see cref="IPasswordResetService"/>, which sets the password.
/// </summary>
public interface IStaffInvitationService
{
    /// <summary>
    /// Emails a link to a login that is on and was never used, and takes back the earlier ones once it is sent. Call it
    /// after the login is saved, outside a transaction: a mail server that is down must not undo the login.
    /// </summary>
    Task<StaffInvitationOutcome> SendAsync(Guid userId, CancellationToken cancellationToken = default);

    /// <summary>Until when each open invitation works, by login; a moment in the past is an invitation that expired.</summary>
    Task<IReadOnlyDictionary<Guid, Instant>> OpenAsync(CancellationToken cancellationToken = default);
}

public enum StaffInvitationOutcome
{
    Sent,

    /// <summary>No such login in this salon.</summary>
    NotFound,

    /// <summary>The login was used already, or is turned off.</summary>
    NotWaiting,

    /// <summary>Three in the last hour; the last link still works.</summary>
    TooMany,

    /// <summary>The mail server refused it; an earlier link still works.</summary>
    EmailFailed,
}

public static class StaffInvitationOutcomeExtensions
{
    /// <summary>What the owner reads after it; the page that adds a login and the one that sends again say the same.</summary>
    public static string Message(this StaffInvitationOutcome outcome, ILocalizationService localizer, string name)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        return localizer.Format($"Identity.Team.Invite.{outcome}", name);
    }
}

internal sealed class StaffInvitationService(
    SalonDbContext db,
    IUserService users,
    StaffLinkMailer mailer,
    IClock clock,
    ILogger<StaffInvitationService> logger) : IStaffInvitationService
{
    public async Task<StaffInvitationOutcome> SendAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var tenant = await mailer.TenantAsync(cancellationToken).ConfigureAwait(false);
        var user = await users.FindByIdAsync(userId, cancellationToken).ConfigureAwait(false);
        if (user is null)
        {
            return StaffInvitationOutcome.NotFound;
        }

        if (!StaffLoginLinkRules.CanBeInvited(user))
        {
            return StaffInvitationOutcome.NotWaiting;
        }

        var now = clock.GetCurrentInstant();
        var invitations = db.StaffLoginLinks.Where(l => l.UserId == userId && l.Purpose == StaffLoginLinkPurpose.Invitation);
        if (await invitations.CountAsync(l => l.CreatedAt > now - StaffLoginLinkRules.InvitationWindow, cancellationToken).ConfigureAwait(false) >= StaffLoginLinkRules.MaxInvitationsPerWindow)
        {
            logger.LogWarning("Invitation for user {UserId} of tenant {TenantId} not sent: too many in the last hour", userId, tenant.Id);
            return StaffInvitationOutcome.TooMany;
        }

        var earlier = await invitations.Where(l => l.UsedAt == null).ToListAsync(cancellationToken).ConfigureAwait(false);
        var token = StaffLoginLinkRules.GenerateToken();
        var link = StaffLoginLinkRules.NewInvitation(tenant.Id, userId, StaffLoginLinkRules.Hash(token), now);
        db.StaffLoginLinks.Add(link);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            await mailer.SendAsync("Identity.Invite.Email", user.Email, tenant, token, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // Nobody got this link: the list must not call the person invited, and an earlier link keeps working.
            db.StaffLoginLinks.Remove(link);
            await db.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
            if (cancellationToken.IsCancellationRequested)
            {
                throw;
            }

            // Only the kind of failure: a mail server's answer often repeats the address.
            logger.LogError("Invitation for user {UserId} of tenant {TenantId} could not be emailed: {Failure}", userId, tenant.Id, ex.GetType().Name);
            return StaffInvitationOutcome.EmailFailed;
        }

        // Sent: only the latest email works. Not cancelled halfway, or two links would stay open.
        earlier.ForEach(l => l.UsedAt = now);
        await db.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
        logger.LogInformation("Invitation {LinkId} emailed to user {UserId} of tenant {TenantId}", link.Id, userId, tenant.Id);
        return StaffInvitationOutcome.Sent;
    }

    public async Task<IReadOnlyDictionary<Guid, Instant>> OpenAsync(CancellationToken cancellationToken = default)
        => await db.StaffLoginLinks
            .Where(l => l.Purpose == StaffLoginLinkPurpose.Invitation && l.UsedAt == null)
            .GroupBy(l => l.UserId)
            .Select(g => new { UserId = g.Key, ExpiresAt = g.Max(l => l.ExpiresAt) })
            .ToDictionaryAsync(l => l.UserId, l => l.ExpiresAt, cancellationToken).ConfigureAwait(false);
}