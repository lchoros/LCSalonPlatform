using System.Globalization;
using System.Net;
using Salon.Core.Messaging;
using Salon.Core.Tenancy;
using Salon.Services.Localization;
using Salon.Services.Notifications;
using Salon.Services.Tenancy;

namespace Salon.Services.Identity;

/// <summary>
/// Emails a staff login link (ADR 0145, ADR 0148) from the current salon. A security message in the salon's language,
/// from resource keys: not a template a salon edits. The secret is in the email and nowhere else.
/// </summary>
internal sealed class StaffLinkMailer(
    ITenantContext tenantContext,
    ITenantLookup tenantLookup,
    IPublicUrlBuilder urls,
    IEmailSender mail,
    ILocalizationService localizer)
{
    public async Task<TenantInfo> TenantAsync(CancellationToken cancellationToken)
    {
        var tenantId = tenantContext.TenantId ?? throw new TenantViolationException("A staff login link belongs to a salon, but no tenant is set in the current scope.");
        return await tenantLookup.FindByIdAsync(tenantId, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Tenant {tenantId} does not exist.");
    }

    /// <param name="keys">Where the words are: <c>{keys}.Subject</c>, <c>.Lead</c> (both with the salon's name), <c>.Expiry</c>, <c>.Ignore</c>.</param>
    public Task SendAsync(string keys, string to, TenantInfo tenant, string token, CancellationToken cancellationToken)
    {
        var culture = CultureInfo.GetCultureInfo(tenant.Culture);
        var address = urls.SalonUrl(tenant.Slug, $"{IPasswordResetService.ResetPath}?token={token}");
        var subject = string.Format(culture, localizer.Get($"{keys}.Subject", tenant.Culture), tenant.Name);
        var lead = string.Format(culture, localizer.Get($"{keys}.Lead", tenant.Culture), tenant.Name);
        var expiry = localizer.Get($"{keys}.Expiry", tenant.Culture);
        var ignore = localizer.Get($"{keys}.Ignore", tenant.Culture);
        var text = $"{lead}\n\n{address}\n\n{expiry}\n{ignore}";
        var html = $"<p>{WebUtility.HtmlEncode(lead)}</p><p><a href=\"{WebUtility.HtmlEncode(address)}\">{WebUtility.HtmlEncode(address)}</a></p><p>{WebUtility.HtmlEncode(expiry)}<br>{WebUtility.HtmlEncode(ignore)}</p>";
        return mail.SendAsync(new EmailMessage(to, subject, html, text), cancellationToken);
    }
}