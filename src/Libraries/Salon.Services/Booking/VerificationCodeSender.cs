using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NodaTime;
using Salon.Core.Booking;
using Salon.Core.Messaging;
using Salon.Data;
using Salon.Services.Messaging;
using Salon.Services.Notifications;
using Salon.Services.Tenancy;

namespace Salon.Services.Booking;

/// <summary>
/// Sends a verification code the way codes go now (ADR 0149): by email to the
/// address typed with it, or by text (<see cref="ChannelForAsync"/>). Both use the salon's own wording of <see cref="MessageTemplateCatalog.BookingCode"/>;
/// the email for an account has <see cref="MessageTemplateCatalog.ClientPortalAccountCode"/>.
/// The code is handed over while the client waits, before anything is stored (ADR 0120): a provider that fails becomes
/// <see cref="VerificationCodeNotSentException"/> and the client presses the button again.
/// </summary>
public interface IVerificationCodeSender
{
    /// <summary>
    /// How the code for this number and address goes. By email, unless the host texts every code, or the number is
    /// already on a card that does not carry this address: then only a text proves that the visitor is that client.
    /// </summary>
    Task<CodeChannel> ChannelForAsync(string phoneE164, string? email, CancellationToken cancellationToken = default);

    /// <summary>Hands <paramref name="code"/> to the text or email provider. <paramref name="email"/> is required for <see cref="CodeChannel.Email"/>.</summary>
    Task SendAsync(CodeChannel channel, TenantInfo tenant, string phoneE164, string? email, string code, PhoneVerificationPurpose purpose, CancellationToken cancellationToken = default);
}

internal sealed class VerificationCodeSender(
    SalonDbContext db,
    ITextCodeAvailability textCodes,
    IMessageTemplateService templates,
    ISmsSender sms,
    IEmailSender emails,
    IClientEmailHtml html,
    ILogger<VerificationCodeSender> logger) : IVerificationCodeSender
{
    public async Task<CodeChannel> ChannelForAsync(string phoneE164, string? email, CancellationToken cancellationToken = default)
        => textCodes.IsOn || await db.Clients.AnyAsync(c => c.Phone == phoneE164 && (c.Email == null || c.Email != email), cancellationToken).ConfigureAwait(false)
            ? CodeChannel.Text
            : CodeChannel.Email;

    public async Task SendAsync(CodeChannel channel, TenantInfo tenant, string phoneE164, string? email, string code, PhoneVerificationPurpose purpose, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        var tokens = BookingSmsTokens.Code(tenant.Name, code);
        if (channel == CodeChannel.Text)
        {
            var text = await templates.RenderAsync(MessageTemplateCatalog.BookingCode, MessageChannel.Sms, tenant.Culture, tokens, cancellationToken).ConfigureAwait(false);
            await sms.SendCodeAsync(new SmsMessage(phoneE164, text.Body), tenant.Id, purpose, logger, cancellationToken).ConfigureAwait(false);
            return;
        }

        ArgumentException.ThrowIfNullOrEmpty(email);
        // Somebody making an account books nothing (ADR 0159).
        var template = purpose == PhoneVerificationPurpose.ClientAccount ? MessageTemplateCatalog.ClientPortalAccountCode : MessageTemplateCatalog.BookingCode;
        var rendered = await templates.RenderAsync(template, MessageChannel.Email, tenant.Culture, tokens, cancellationToken).ConfigureAwait(false);
        var message = new EmailMessage(email, rendered.Subject ?? tenant.Name, await html.ToHtmlAsync(rendered.Body, tenant, cancellationToken).ConfigureAwait(false), rendered.Body);
        try
        {
            await emails.SendAsync(message, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (!(ex is OperationCanceledException && cancellationToken.IsCancellationRequested))
        {
            // The type only: a provider's message may carry the address, and the code is in the body.
            logger.LogWarning(
                "Verification code for tenant {TenantId} could not be emailed ({Purpose}): {ErrorType}; nothing stored, the client is asked to try again",
                tenant.Id,
                purpose,
                ex.GetType().Name);
            throw new VerificationCodeNotSentException(purpose, ex.GetType().Name);
        }
    }
}

/// <summary>The rows that count towards the hourly limit of codes (ADR 0014): to one number, or to one email address (ADR 0149).</summary>
internal static class VerificationCodeLimits
{
    public static IQueryable<PhoneVerification> CodesSentTo(this IQueryable<PhoneVerification> rows, CodeChannel channel, string phoneE164, string? email, Instant now)
    {
        var since = now.Minus(PhoneVerificationRules.CodeRateWindow);
        return channel == CodeChannel.Email
            ? rows.Where(v => v.Channel == CodeChannel.Email && v.Email == email && v.CreatedAt > since)
            : rows.Where(v => v.PhoneE164 == phoneE164 && v.CreatedAt > since);
    }
}