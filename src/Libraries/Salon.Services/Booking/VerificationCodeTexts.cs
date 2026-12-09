using Microsoft.Extensions.Logging;
using Salon.Core.Booking;
using Salon.Core.Messaging;

namespace Salon.Services.Booking;

/// <summary>
/// Hands a verification code to the text provider while the client waits on the page (ADR 0120). A provider that
/// fails for a moment (the Log provider's mail copy refused, a gateway timing out) becomes
/// <see cref="VerificationCodeNotSentException"/> after one warning with the salon and the flow; the caller sends before
/// it stores anything, so the failed try leaves no row behind. A request the client abandoned is not a failure: its
/// cancellation goes on as it is.
/// </summary>
internal static class VerificationCodeTexts
{
    public static async Task SendCodeAsync(
        this ISmsSender sms,
        SmsMessage message,
        Guid tenantId,
        PhoneVerificationPurpose purpose,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sms);
        ArgumentNullException.ThrowIfNull(logger);
        try
        {
            await sms.SendAsync(message, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (!(ex is OperationCanceledException && cancellationToken.IsCancellationRequested))
        {
            // The type only: a provider's message may carry the number, and the code is in the text.
            logger.LogWarning(
                "Verification code for tenant {TenantId} could not be sent by {Provider} ({Purpose}): {ErrorType}; nothing stored, the client is asked to try again",
                tenantId,
                sms.SystemName,
                purpose,
                ex.GetType().Name);
            throw new VerificationCodeNotSentException(purpose, ex.GetType().Name);
        }
    }
}