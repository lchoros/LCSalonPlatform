using System.Globalization;
using NodaTime;
using Salon.Services.Formatting;
using Salon.Services.Localization;

namespace Salon.Web.Features.Appointments.Calendar;

/// <summary>How the diary names a visit's processing gap and its parts (ADR 0135, ADR 0043): the words, kept out of the view.</summary>
public static class CalendarText
{
    /// <summary>"Processing 11:00–12:00".</summary>
    public static string Gap(ILocalizationService localizer, LocalTime start, LocalTime end, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        return localizer.Format("Appointments.Calendar.Gap", start.ToShortTime(culture), end.ToShortTime(culture));
    }

    /// <summary>Why the card's move form has no times: the day is over, too far ahead (ADR 0171), or full for this person.</summary>
    public static string NoSlots(ILocalizationService localizer, AppointmentCard card, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(card);
        return card.MoveDate > card.LastDay
            ? DeskReachText.TooFar(localizer, card.LastDay, culture)
            : localizer[card.MoveDate < card.Today ? "Appointments.Calendar.Move.PastDay" : "Appointments.Calendar.Move.NoSlots"];
    }

    /// <summary>"1/2" or "2/2" for a visit drawn in two parts; null for a visit drawn whole.</summary>
    public static string? Part(ILocalizationService localizer, CalendarBlock block)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(block);
        return block.IsSplit ? localizer.Format("Appointments.Calendar.Part", block.Part!.Number, block.Part.Of) : null;
    }

    /// <summary>
    /// The block's tooltip: the whole visit's time, the client and the service, then which part and the gap for a visit
    /// that has one, so a short block still tells the whole story on hover.
    /// </summary>
    public static string Title(ILocalizationService localizer, CalendarBlock block, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(block);
        var title = $"{block.Start.ToShortTime(culture)}–{block.End.ToShortTime(culture)} {block.ClientFirstName} · {block.ServiceName}";
        if (Part(localizer, block) is { } part)
        {
            title += $" · {part}";
        }

        return block.Part is { } gap ? $"{title} · {Gap(localizer, gap.GapStart, gap.GapEnd, culture)}" : title;
    }
}