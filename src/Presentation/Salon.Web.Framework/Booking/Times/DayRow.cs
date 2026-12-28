using NodaTime;

namespace Salon.Web.Framework.Booking.Times;

/// <summary>
/// What the shared row of days shows (<c>_DayArrows</c> and <c>_DayRow</c>): the days, the chosen one, and the page's own
/// addresses for a day and for the earlier and later days (null where there are none).
/// </summary>
public sealed record DayRow(IReadOnlyList<DayOption> Days, LocalDate Selected, string? EarlierPath, string? LaterPath, Func<LocalDate, string> DayPath)
{
    /// <summary>What to say when the chosen day has no free time; the sentence for all the days takes their number.</summary>
    public string NoTimesKey => Days.Any(d => d.HasSlots)
        ? "Booking.Public.NoSlotsOnDay"
        : EarlierPath is null ? "Booking.Public.NoSlotsAtAll" : "Booking.Public.NoSlotsInTheseDays";
}