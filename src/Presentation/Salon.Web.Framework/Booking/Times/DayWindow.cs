using NodaTime;

namespace Salon.Web.Framework.Booking.Times;

/// <summary>
/// The days a client pages through (ADR 0079, ADR 0167): up to two weeks at a time, sliding between today and the last day
/// the salon lets clients book. The booking's time page and the client's change page ask for their days here.
/// </summary>
public sealed record DayWindow
{
    public const int DaysShown = 14;

    private readonly LocalDate _today;
    private readonly LocalDate _horizon;

    private DayWindow(LocalDate today, LocalDate horizon, LocalDate first)
    {
        _today = today;
        _horizon = horizon;
        First = first;
        Last = LocalDate.Min(first.PlusDays(DaysShown - 1), horizon);
    }

    public LocalDate First { get; }

    public LocalDate Last { get; }

    /// <summary>First day of the previous window, when this one does not already start today.</summary>
    public LocalDate? EarlierFrom => First > _today ? LocalDate.Max(_today, First.PlusDays(-DaysShown)) : null;

    /// <summary>First day of the next window, when the salon's booking horizon reaches past this one.</summary>
    public LocalDate? LaterFrom => Last < _horizon ? Last.PlusDays(1) : null;

    /// <summary>The window that starts on <paramref name="from"/>; null or the past means today, and it never starts past the horizon.</summary>
    public static DayWindow StartingOn(LocalDate? from, LocalDate today, int maxAdvanceDays)
    {
        var horizon = today.PlusDays(Math.Max(maxAdvanceDays, 0));
        return new DayWindow(today, horizon, from is { } day && day > today ? LocalDate.Min(day, horizon) : today);
    }

    /// <summary>The window that holds <paramref name="day"/>, one of those the arrows lead to from today; the nearest one when it is out of reach.</summary>
    public static DayWindow Holding(LocalDate day, LocalDate today, int maxAdvanceDays)
    {
        var ahead = Math.Clamp(Period.DaysBetween(today, day), 0, Math.Max(maxAdvanceDays, 0));
        return StartingOn(today.PlusDays(ahead / DaysShown * DaysShown), today, maxAdvanceDays);
    }

    public bool Holds(LocalDate day) => day >= First && day <= Last;

    public IReadOnlyList<DayOption> Days(Func<LocalDate, bool> hasSlots)
        => [.. Enumerable.Range(0, Period.DaysBetween(First, Last) + 1).Select(First.PlusDays).Select(d => new DayOption(d, hasSlots(d)))];
}