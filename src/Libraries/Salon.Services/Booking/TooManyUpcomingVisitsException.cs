using Salon.Services.Appointments;

namespace Salon.Services.Booking;

/// <summary>
/// A new client booking online already holds as many upcoming visits as the salon allows before the first one (ADR 0149).
/// A kind of <see cref="SlotNoLongerAvailableException"/>, as <see cref="ClientAlreadyBookedException"/> is, so a page
/// that does not know it still refuses the booking; the pages that do say why and offer no other time.
/// </summary>
public sealed class TooManyUpcomingVisitsException : SlotNoLongerAvailableException
{
    public TooManyUpcomingVisitsException()
        : base("A new client already holds as many upcoming visits as the salon allows.")
    {
    }

    public TooManyUpcomingVisitsException(string message)
        : base(message)
    {
    }

    public TooManyUpcomingVisitsException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}