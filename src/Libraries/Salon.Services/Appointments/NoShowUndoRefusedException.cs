namespace Salon.Services.Appointments;

/// <summary>A no-show that cannot be undone (ADR 0161); <see cref="Refusal"/> is what the page says.</summary>
public class NoShowUndoRefusedException : InvalidOperationException
{
    public NoShowUndoRefusedException()
    {
    }

    public NoShowUndoRefusedException(string message)
        : base(message)
    {
    }

    public NoShowUndoRefusedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public NoShowUndoRefusedException(NoShowUndoRefusal refusal, Exception? innerException = null)
        : base($"The no-show cannot be undone: {refusal}.", innerException)
    {
        Refusal = refusal;
    }

    public NoShowUndoRefusal Refusal { get; }
}