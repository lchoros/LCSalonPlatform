namespace Salon.Core.Booking;

/// <summary>
/// How a verification code went to the client (ADR 0149). A text costs the salon money on every request, so codes go by
/// email unless the host turns text codes on; the row remembers which, because the code proves only that address.
/// </summary>
public enum CodeChannel
{
    /// <summary>Texted to <see cref="PhoneVerification.PhoneE164"/> (ADR 0014): the number is proven.</summary>
    Text = 1,

    /// <summary>Emailed to <see cref="PhoneVerification.Email"/>: the address is proven, the number is not.</summary>
    Email = 2,
}