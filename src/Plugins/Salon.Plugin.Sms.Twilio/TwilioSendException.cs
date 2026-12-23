namespace Salon.Plugin.Sms.Twilio;

/// <summary>
/// Twilio did not take the text. Carries the HTTP status and Twilio's error code (21608: a trial account texting an
/// unverified number; 21211: not a valid number), never Twilio's own message, which names the number.
/// </summary>
public sealed class TwilioSendException : Exception
{
    public TwilioSendException()
    {
    }

    public TwilioSendException(string message)
        : base(message)
    {
    }

    public TwilioSendException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public TwilioSendException(int status, int? code)
        : base(code is { } twilioCode
            ? $"Twilio refused the text: HTTP {status}, error {twilioCode} (https://www.twilio.com/docs/errors/{twilioCode})."
            : $"Twilio refused the text: HTTP {status}.")
    {
        Status = status;
        Code = code;
    }

    public int Status { get; }

    /// <summary>Twilio's error code, or null when the answer was not Twilio's JSON.</summary>
    public int? Code { get; }
}