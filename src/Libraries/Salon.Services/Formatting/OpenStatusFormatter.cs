using Salon.Core.Staff;
using Salon.Services.Localization;

namespace Salon.Services.Formatting;

/// <summary>
/// Whether the salon is open now, as one line a client reads (ADR 0108): "Open now · closes 18:00", "Closed now · opens
/// at 09:30" later the same day, or "Closed now · opens Tue 09:30" on another day. Here rather than in the page's slice
/// so the wording is unit tested next to <see cref="OpeningHours.At"/>.
/// </summary>
public static class OpenStatusFormatter
{
    public static string ToOpenStatus(this OpenState state, ILocalizationService localizer)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(localizer);
        return state switch
        {
            { IsOpen: true } => localizer.Format("Booking.About.OpenNow", state.Time.ToClockTime()),
            { IsToday: true } => localizer.Format("Booking.About.OpensToday", state.Time.ToClockTime()),
            _ => localizer.Format("Booking.About.OpensOn", localizer[$"Common.DayShort.{state.Day}"], state.Time.ToClockTime()),
        };
    }
}