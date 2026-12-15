using Salon.Core.Settings;
using Salon.Services.Settings;
using Salon.Services.Tenancy;

namespace Salon.Services.Notifications;

/// <summary>
/// The HTML part of every email to a client (ADR 0025), with the salon's own logo at its top when it has one (ADR 0132,
/// follow-up). The one place that adds the logo, so no template carries it: the confirmation, the reminders, the moved
/// and cancelled messages, the personal link and the receipt all come through here. The plain-text part is the
/// caller's and is never touched.
/// </summary>
public interface IClientEmailHtml
{
    /// <summary>
    /// <see cref="EmailBodies.ToHtml(string)"/> of the text, byte for byte, for a salon without a logo; with one, the
    /// logo above it at its absolute address on the salon's own host, in the public header's box, with the salon's name
    /// as its alt text.
    /// </summary>
    Task<string> ToHtmlAsync(string text, TenantInfo salon, CancellationToken cancellationToken = default);
}

internal sealed class ClientEmailHtml(ISalonLogoService logos, IPublicUrlBuilder urls) : IClientEmailHtml
{
    public async Task<string> ToHtmlAsync(string text, TenantInfo salon, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(salon);

        // Read through the tenant filter: the salon in scope is the salon the email is from.
        var logo = await logos.CurrentAsync(cancellationToken).ConfigureAwait(false);
        if (logo is null)
        {
            return EmailBodies.ToHtml(text);
        }

        var box = SalonLogoRules.Box(logo.Size);
        var url = urls.SalonUrl(salon.Slug, SalonLogoPaths.For(logo.Id, logo.Version));
        return EmailBodies.ToHtml(text, new EmailLogo(url, salon.Name, box.Width, box.Height));
    }
}