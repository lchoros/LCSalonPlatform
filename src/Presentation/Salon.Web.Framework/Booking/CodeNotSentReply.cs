using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Salon.Services.Booking;
using Salon.Web.Framework.Alerts;

namespace Salon.Web.Framework.Booking;

/// <summary>
/// How the client's pages and the booking API answer a code that could not be texted (ADR 0120): the sentence under
/// <see cref="MessageKey"/> on the page the client typed on, a 503 with a short <c>Retry-After</c> because the failure
/// is the provider's and passes, and one alert to the developer (repeats are grouped by <see cref="IDeveloperAlerts"/>),
/// since the error page that used to tell them is no longer shown.
/// </summary>
public static class CodeNotSentReply
{
    /// <summary>"We could not send your code just now. Please try again in a moment."</summary>
    public const string MessageKey = "Booking.Public.CodeNotSent";

    /// <summary>Seconds a client or the app may wait before pressing the button again.</summary>
    public const int RetryAfterSeconds = 30;

    /// <summary>Marks the response as a temporary failure and tells the developer which flow could not send.</summary>
    public static async Task MarkAsync(HttpContext httpContext, VerificationCodeNotSentException notSent)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(notSent);

        httpContext.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        httpContext.Response.Headers.RetryAfter = RetryAfterSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (httpContext.RequestServices.GetService<IDeveloperAlerts>() is { } alerts)
        {
            await alerts.RaiseAsync(
                "A verification code could not be sent",
                $"Flow: {notSent.Purpose}\nRequest: {httpContext.Request.Method} {httpContext.Request.Path}\nRequest number: {httpContext.TraceIdentifier}\nError type: {notSent.ErrorType}",
                CancellationToken.None).ConfigureAwait(false);
        }
    }
}