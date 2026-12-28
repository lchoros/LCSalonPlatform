namespace Salon.Services.Availability;

/// <summary>
/// Who is asking for the times, and so whether a visit's processing gap counts as free (ADR 0135), whether the
/// salon's notice applies (ADR 0160) and how far ahead the diary is open (ADR 0171).
/// <see cref="SlotRule"/> is not a proxy for this: <see cref="SlotRule.Bookable"/> is asked for by the desk and by the
/// public booking service alike, so gating gaps on it would let a crafted online request into a gap the salon has
/// closed. The audience is therefore said outright, and defaults to the salon's own setting.
/// </summary>
public enum GapAudience
{
    /// <summary>
    /// The client's own pages, the app and the online booking flow: a gap is free only when the salon has switched on
    /// <see cref="Core.Settings.BookingSettings.OnlineBookingInGaps"/>, which it is not by default. No time sooner than <see cref="Core.Settings.BookingSettings.MinNoticeMinutes"/>
    /// or further ahead than <see cref="Core.Settings.BookingSettings.OnlineAdvanceDays"/>.
    /// </summary>
    Online = 0,

    /// <summary>The desk and the diary: reception can see the gap and drop a booking into it, whatever the setting says, book somebody who has just walked in, and book up to <see cref="Core.Settings.BookingSettings.DeskAdvanceDays"/> ahead.</summary>
    Desk = 1,
}