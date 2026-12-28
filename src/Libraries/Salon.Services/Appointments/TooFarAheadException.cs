using NodaTime;

namespace Salon.Services.Appointments;

/// <summary>
/// The desk asked for a day past the year it can book (ADR 0171). A kind of <see cref="SlotNoLongerAvailableException"/>, as
/// <see cref="ClientAlreadyBookedException"/> is, so a page that does not know it still says "pick another time".
/// </summary>
public sealed class TooFarAheadException(LocalDate lastDay) : SlotNoLongerAvailableException($"The desk books up to {lastDay}.")
{
    /// <summary>The last day the desk can book.</summary>
    public LocalDate LastDay { get; } = lastDay;
}