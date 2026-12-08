using NodaTime;

namespace Salon.Core.Staff;

/// <summary>One day of the salon's week as a client reads it (ADR 0108).</summary>
/// <param name="Hours">From the first person's start to the last person's end; null when nobody works that day.</param>
public sealed record OpeningDay(IsoDayOfWeek Day, TimeRange? Hours)
{
    public bool IsOpen => Hours is not null;
}

/// <summary>Whether the salon is open at a moment, and when that changes (ADR 0108).</summary>
/// <param name="IsOpen">Open at the moment asked about.</param>
/// <param name="Day">The day of the change: today for a closing time, the day it opens next while closed.</param>
/// <param name="Time">The closing time while open; the opening time while closed.</param>
/// <param name="IsToday">The change is later on the same day.</param>
public sealed record OpenState(bool IsOpen, IsoDayOfWeek Day, LocalTime Time, bool IsToday);

/// <summary>
/// The opening hours on the salon's "About us" page (ADR 0108). The salon keeps no table of opening hours, so they are
/// read off the weekly rota of the people who take bookings: a weekday runs from the earliest start to the latest end
/// of anybody working it, and a day nobody works is closed. Time off and one-off changes do not move the table: it is
/// the usual week. Pure; the caller passes the rota of active, bookable people and the salon's local time.
/// </summary>
public static class OpeningHours
{
    /// <summary>Monday to Sunday, each with its hours or closed.</summary>
    public static IReadOnlyList<OpeningDay> Week(IEnumerable<WorkingHours> rota)
    {
        ArgumentNullException.ThrowIfNull(rota);

        var byDay = rota.ToLookup(row => row.Day);
        return
        [
            .. WorkingHoursRules.Week.Select(day => byDay[day].Any()
                ? new OpeningDay(day, new TimeRange(byDay[day].Min(row => row.Start), byDay[day].Max(row => row.End)))
                : new OpeningDay(day, null)),
        ];
    }

    /// <summary>True when at least one day of the week is open; without that the page says nothing about hours.</summary>
    public static bool HasHours(IReadOnlyList<OpeningDay> week)
    {
        ArgumentNullException.ThrowIfNull(week);
        return week.Any(day => day.IsOpen);
    }

    /// <summary>
    /// Open or closed at <paramref name="now"/> (the salon's local time), with the closing time or the next opening,
    /// looking up to a week ahead; null when the week has no open day.
    /// </summary>
    public static OpenState? At(IReadOnlyList<OpeningDay> week, LocalDateTime now)
    {
        ArgumentNullException.ThrowIfNull(week);
        if (!HasHours(week))
        {
            return null;
        }

        var hours = week.ToDictionary(day => day.Day, day => day.Hours);
        var today = now.DayOfWeek;
        var time = now.TimeOfDay;
        if (hours.GetValueOrDefault(today) is { } open && time >= open.Start && time < open.End)
        {
            return new OpenState(true, today, open.End, true);
        }

        // Later today, then the next seven days: the last of them is today's weekday again, for a salon open one day a week.
        if (hours.GetValueOrDefault(today) is { } later && time < later.Start)
        {
            return new OpenState(false, today, later.Start, true);
        }

        for (var ahead = 1; ahead <= 7; ahead++)
        {
            var day = now.Date.PlusDays(ahead).DayOfWeek;
            if (hours.GetValueOrDefault(day) is { } next)
            {
                return new OpenState(false, day, next.Start, false);
            }
        }

        return null;
    }
}