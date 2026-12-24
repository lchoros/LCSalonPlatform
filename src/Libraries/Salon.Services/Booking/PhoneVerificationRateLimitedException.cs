using Salon.Core.Booking;

namespace Salon.Services.Booking;

/// <summary>Too many codes went to one phone number inside the window (ADR 0014); the UI asks the client to wait.</summary>
public sealed class PhoneVerificationRateLimitedException : InvalidOperationException
{
    public PhoneVerificationRateLimitedException()
        : base("Too many verification codes were requested for this phone number; try again later.")
    {
    }

    public PhoneVerificationRateLimitedException(string message)
        : base(message)
    {
    }

    public PhoneVerificationRateLimitedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>Too many codes to one email address (ADR 0149) or, for <see cref="CodeChannel.Text"/>, to one number.</summary>
    public PhoneVerificationRateLimitedException(CodeChannel channel)
        : base(channel == CodeChannel.Email
            ? "Too many verification codes were requested for this email address; try again later."
            : "Too many verification codes were requested for this phone number; try again later.")
    {
        Channel = channel;
    }

    /// <summary>Where the codes went: the page names that field.</summary>
    public CodeChannel Channel { get; } = CodeChannel.Text;
}