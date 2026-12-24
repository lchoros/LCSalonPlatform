using MailKit.Net.Smtp;

namespace Salon.Services.Notifications;

/// <summary>
/// What a failed hand-over says about the message (ADR 0152). A provider that could not be reached, or that answered no,
/// has not sent it, so it can be sent again. One that went quiet after it was asked may have: a time-out, or a line
/// that broke in the middle. Then nobody knows, and a second copy is worse than none.
/// </summary>
public static class SendFailure
{
    /// <summary>True only when the message certainly did not go.</summary>
    public static bool WasRefused(Exception failure)
    {
        ArgumentNullException.ThrowIfNull(failure);
        return failure switch
        {
            OperationCanceledException or TimeoutException or IOException or SmtpProtocolException => false,
            HttpRequestException http => http.HttpRequestError is HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError or HttpRequestError.SecureConnectionError,
            _ => true,
        };
    }
}