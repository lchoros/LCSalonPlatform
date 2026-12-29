namespace Salon.Core.Payments;

public enum NoticeUnit
{
    Hours = 0,
    Days = 1,
}

/// <summary>
/// The free period of the cancellation policy as people say it (ADR 0173): "14 days", not "336 hours". It is stored in
/// hours. Whole days are said as days from three up; "24 hours" and "48 hours" stay as salons say them.
/// </summary>
public readonly record struct NoticePeriod(int Count, NoticeUnit Unit)
{
    private const int HoursInDay = 24;
    private const int FewestDays = 3;

    /// <summary>The same period in hours; a long, so that any number typed can be compared with the limit.</summary>
    public long Hours => Unit == NoticeUnit.Days ? (long)Count * HoursInDay : Count;

    public static NoticePeriod From(int hours)
        => hours >= FewestDays * HoursInDay && hours % HoursInDay == 0
            ? new NoticePeriod(hours / HoursInDay, NoticeUnit.Days)
            : new NoticePeriod(hours, NoticeUnit.Hours);
}