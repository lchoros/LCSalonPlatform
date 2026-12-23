namespace Salon.Services.Availability;

/// <summary>
/// Which start times are asked for (ADR 0111). Unless the salon has switched on
/// <see cref="Core.Settings.BookingSettings.TidyStartTimes"/>, all three give the plain grid of the clock, unchanged.
/// </summary>
/// <remarks>
/// This is not who is asking, and must not be used as if it were (ADR 0135): <see cref="Bookable"/> is asked for by the
/// desk and by the public booking service alike. <see cref="GapAudience"/> says the audience.
/// </remarks>
public enum SlotRule
{
    /// <summary>The plain grid of the clock (ADR 0012): what the desk and the diary are offered, always.</summary>
    Grid = 0,

    /// <summary>
    /// What a client is offered on the booking pages, the app and their own "change the time" page: with the setting
    /// on, start times that suit the diary.
    /// </summary>
    Client = 1,

    /// <summary>
    /// What a booking is checked against: every start a client may have been offered, or the desk may have chosen. With
    /// the setting on, the client's starts and the grid's together; a start in both keeps the client's person.
    /// </summary>
    Bookable = 2,
}