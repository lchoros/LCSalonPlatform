namespace Salon.Services.Appointments;

/// <summary>
/// A client booking or moving their own visit online asked for a time that overlaps another of their active visits
/// (ADR 0135): the client is in the salon for the whole visit, so the second one is refused. A kind of
/// <see cref="SlotNoLongerAvailableException"/>, so every page that turns that into "pick another time" still does; the
/// pages that know it say why. The desk is never refused for this, only told.
/// </summary>
public sealed class ClientAlreadyBookedException : SlotNoLongerAvailableException
{
    public ClientAlreadyBookedException()
        : base("The client already has a visit at this time.")
    {
    }

    public ClientAlreadyBookedException(string message)
        : base(message)
    {
    }

    public ClientAlreadyBookedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
