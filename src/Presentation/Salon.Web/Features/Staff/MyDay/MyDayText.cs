using System.Globalization;
using NodaTime;
using Salon.Services.Formatting;
using Salon.Services.Localization;

namespace Salon.Web.Features.Staff.MyDay;

/// <summary>How "My day" writes times, lengths, a week's hours and time off (ADR 0125, ADR 0043): kept out of the view.</summary>
public static class MyDayText
{
    /// <summary>"10:00–10:30".</summary>
    public static string Time(MyVisit visit, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(visit);
        ArgumentNullException.ThrowIfNull(culture);
        return $"{visit.Start.ToShortTime(culture)}–{visit.End.ToShortTime(culture)}";
    }

    /// <summary>"45 min".</summary>
    public static string Length(ILocalizationService localizer, MyVisit visit)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(visit);
        return localizer.Format("Staff.MyDay.Minutes", visit.Minutes);
    }

    /// <summary>"Processing 11:00–12:00, you're free" for a visit with a processing gap (ADR 0135); null for one without.</summary>
    public static string? Gap(ILocalizationService localizer, MyVisit visit, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(visit);
        return visit.Gap is { } gap ? localizer.Format("Staff.MyDay.Gap", gap.Start.ToShortTime(culture), gap.End.ToShortTime(culture)) : null;
    }

    /// <summary>"Wed 9 Dec 2026": the day in the bar, short enough for a phone beside the arrows, as the day list writes it.</summary>
    public static string Day(LocalDate day, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        return day.ToString("ddd d MMM yyyy", culture);
    }

    /// <summary>"Mon 7 Dec".</summary>
    public static string WeekDay(LocalDate date, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        return date.ToString("ddd d MMM", culture);
    }

    /// <summary>"09:00–13:00, 14:00–17:00", or "Not working" for a day off the rota.</summary>
    public static string Hours(ILocalizationService localizer, MyWeekDay day)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(day);
        return day.Hours.Count == 0
            ? localizer["Staff.MyDay.NotWorking"]
            : string.Join(", ", day.Hours.Select(r => $"{r.Start.ToClockTime()}–{r.End.ToClockTime()}"));
    }

    /// <summary>"Time off" for a whole day, "Time off 10:00–11:00" for part of one.</summary>
    public static string Off(ILocalizationService localizer, MyTimeOff off)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(off);
        return off.IsWholeDay
            ? localizer["Staff.MyDay.TimeOff.WholeDay"]
            : localizer.Format("Staff.MyDay.TimeOff.Part", $"{off.Start!.Value.ToClockTime()}–{off.End!.Value.ToClockTime()}");
    }

    /// <summary>"Wed 16 Dec", or "Wed 16 Dec – Fri 18 Dec" for several days.</summary>
    public static string Dates(MyTimeOff off, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(off);
        ArgumentNullException.ThrowIfNull(culture);
        return off.From == off.To ? WeekDay(off.From, culture) : $"{WeekDay(off.From, culture)} – {WeekDay(off.To, culture)}";
    }

    /// <summary>The hours of each day of a partial absence, or "Whole days".</summary>
    public static string Span(ILocalizationService localizer, MyTimeOff off)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(off);
        return off.IsWholeDay ? localizer["Staff.MyDay.TimeOff.Whole"] : $"{off.Start!.Value.ToClockTime()}–{off.End!.Value.ToClockTime()}";
    }
}