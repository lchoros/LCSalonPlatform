using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NodaTime;
using Salon.Core.Identity;
using Salon.Core.Messaging;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Services.Localization;
using Salon.Services.Notifications;
using Salon.Services.Tenancy;

namespace Salon.Services.Identity;

/// <summary>"Forgot password?" for a salon's staff (ADR 0145), in the current salon only.</summary>
public interface IPasswordResetService
{
    /// <summary>The page a link leads to, on the salon's own address.</summary>
    public const string ResetPath = "/account/reset-password";

    /// <summary>
    /// Emails a reset link to the active login of this salon with <paramref name="email"/>. Says nothing either way and
    /// never throws for a missing login, a limit reached or a mail server that is down: the page answers the same.
    /// </summary>
    Task RequestAsync(string? email, CancellationToken cancellationToken = default);

    /// <summary>True when the link would set a password now. Opening the page uses nothing.</summary>
    Task<bool> WorksAsync(string? token, CancellationToken cancellationToken = default);

    /// <summary>
    /// Sets the password through the link and spends it, ends a lockout and signs the login out everywhere. False when
    /// the link does not work here (unknown, another salon's, used, taken back or expired). The password must already
    /// meet the rules; the user service checks them again.
    /// </summary>
    Task<bool> ResetAsync(string? token, string password, CancellationToken cancellationToken = default);
}

internal sealed class PasswordResetService(
    SalonDbContext db,
    IUserService users,
    ITenantContext tenantContext,
    ITenantLookup tenantLookup,
    IPublicUrlBuilder urls,
    IEmailSender mail,
    ILocalizationService localizer,
    IClock clock,
    ILogger<PasswordResetService> logger) : IPasswordResetService
{
    public async Task RequestAsync(string? email, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return;
        }

        var tenant = await TenantAsync(cancellationToken).ConfigureAwait(false);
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
        await TakeBackOpenLinksAsync(user.Id, now, cancellationToken).ConfigureAwait(false);
        var token = StaffLoginLinkRules.GenerateToken();
        var link = StaffLoginLinkRules.NewReset(tenant.Id, user.Id, StaffLoginLinkRules.Hash(token), now);
        db.StaffLoginLinks.Add(link);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        var address = urls.SalonUrl(tenant.Slug, $"{IPasswordResetService.ResetPath}?token={token}");
        try
        {
            await mail.SendAsync(Message(user.Email, tenant, address), cancellationToken).ConfigureAwait(false);
            logger.LogInformation("Password reset link {LinkId} emailed to user {UserId} of tenant {TenantId}", link.Id, user.Id, tenant.Id);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The page answers the same; the developer sees why in the log.
            logger.LogError(ex, "Password reset link {LinkId} for user {UserId} of tenant {TenantId} could not be emailed", link.Id, user.Id, tenant.Id);
        }
    }

    public async Task<bool> WorksAsync(string? token, CancellationToken cancellationToken = default)
        => await FindWorkingAsync(token, cancellationToken).ConfigureAwait(false) is not null;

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

        // The password first: it hashes it and rotates the security stamp, which ends every session of this login
        // (ADR 0009). A password the user service refuses throws here, before the link is spent.
        await users.SetPasswordAsync(user.Id, password, cancellationToken).ConfigureAwait(false);

        var now = clock.GetCurrentInstant();
        link.UsedAt = now;
        user.FailedLoginCount = 0;
        user.LockedOutUntil = null;
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await TakeBackOpenLinksAsync(user.Id, now, cancellationToken).ConfigureAwait(false);
        logger.LogInformation("Password of user {UserId} of tenant {TenantId} set through reset link {LinkId}", user.Id, link.TenantId, link.Id);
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
        var link = await db.StaffLoginLinks.FirstOrDefaultAsync(l => l.TokenHash == hash && l.Purpose == StaffLoginLinkPurpose.Reset, cancellationToken).ConfigureAwait(false);
        return link is not null && StaffLoginLinkRules.Works(link, clock.GetCurrentInstant()) ? link : null;
    }

    private async Task TakeBackOpenLinksAsync(Guid userId, Instant now, CancellationToken cancellationToken)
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

    /// <summary>A security message in the salon's language, from resource keys: not a template a salon edits.</summary>
    private EmailMessage Message(string to, TenantInfo tenant, string address)
    {
        var subject = string.Format(System.Globalization.CultureInfo.GetCultureInfo(tenant.Culture), localizer.Get("Identity.Reset.Email.Subject", tenant.Culture), tenant.Name);
        var lead = string.Format(System.Globalization.CultureInfo.GetCultureInfo(tenant.Culture), localizer.Get("Identity.Reset.Email.Lead", tenant.Culture), tenant.Name);
        var expiry = localizer.Get("Identity.Reset.Email.Expiry", tenant.Culture);
        var ignore = localizer.Get("Identity.Reset.Email.Ignore", tenant.Culture);
        var text = $"{lead}\n\n{address}\n\n{expiry}\n{ignore}";
        var html = $"<p>{WebUtility.HtmlEncode(lead)}</p><p><a href=\"{WebUtility.HtmlEncode(address)}\">{WebUtility.HtmlEncode(address)}</a></p><p>{WebUtility.HtmlEncode(expiry)}<br>{WebUtility.HtmlEncode(ignore)}</p>";
        return new EmailMessage(to, subject, html, text);
    }

    private async Task<TenantInfo> TenantAsync(CancellationToken cancellationToken)
    {
        var tenantId = tenantContext.TenantId ?? throw new TenantViolationException("A password reset belongs to a salon, but no tenant is set in the current scope.");
        return await tenantLookup.FindByIdAsync(tenantId, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Tenant {tenantId} does not exist.");
    }
}