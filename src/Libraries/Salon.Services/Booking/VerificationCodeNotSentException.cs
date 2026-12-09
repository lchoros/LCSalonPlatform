using Salon.Core.Booking;

namespace Salon.Services.Booking;

/// <summary>
/// The text with a verification code could not be handed to the provider (ADR 0120): nothing was stored for it, and the
/// page or the app asks the client to try again in a moment. Carries the flow and the kind of failure only; the
/// provider's own exception is not kept, because its message may name the number.
/// </summary>
public sealed class VerificationCodeNotSentException : Exception
{
    public VerificationCodeNotSentException()
        : this(PhoneVerificationPurpose.Booking, nameof(Exception))
    {
    }

    public VerificationCodeNotSentException(string message)
        : base(message)
    {
        ErrorType = nameof(Exception);
    }

    public VerificationCodeNotSentException(string message, Exception innerException)
        : base(message, innerException)
    {
        ErrorType = innerException?.GetType().Name ?? nameof(Exception);
    }

    public VerificationCodeNotSentException(PhoneVerificationPurpose purpose, string errorType)
        : base($"The verification code for {purpose} could not be sent ({errorType}); nothing was stored and the client was asked to try again.")
    {
        Purpose = purpose;
        ErrorType = errorType;
    }

    /// <summary>Which flow was asking: a booking, the waitlist or "My bookings".</summary>
    public PhoneVerificationPurpose Purpose { get; }

    /// <summary>The type name of what the provider threw, for the developer; never its message.</summary>
    public string ErrorType { get; }
}