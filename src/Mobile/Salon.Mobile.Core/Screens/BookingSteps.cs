using Salon.Mobile.Core.Localization;

namespace Salon.Mobile.Core.Screens;

/// <summary>
/// "Step 2 of 3", as the web's booking pages say it on a phone (ADR 0118): counted from the staff step, because the
/// service is behind the client already (ADR 0094, 0104). Who with is step 1, the time step 2, the details step 3. The
/// service list and the code carry no step, as on the web; the time keeps "2 of 3" where the staff step was skipped.
/// </summary>
public static class BookingSteps
{
    public const int Count = 3;

    public const int Staff = 1;

    public const int Time = 2;

    public const int Details = 3;

    /// <summary>"Step 2 of 3" in the salon's language.</summary>
    public static string Text(IAppText text, int step)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Format(TextKeys.Step, step, Count);
    }
}
