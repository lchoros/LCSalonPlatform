namespace Salon.Services.Appointments;

/// <summary>
/// The service or the person asked for cannot be booked in this salon: switched off since the page was opened, or not
/// this salon's at all. Not a <see cref="SlotNoLongerAvailableException"/>: another time would not help, the client has to
/// choose a service or a person again. Every other <see cref="InvalidOperationException"/> stays what it is, a fault in the code.
/// </summary>
public sealed class NoLongerBookableException : InvalidOperationException
{
    public NoLongerBookableException()
        : base("The service or the person can no longer be booked.")
    {
    }

    public NoLongerBookableException(string message)
        : base(message)
    {
    }

    public NoLongerBookableException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}