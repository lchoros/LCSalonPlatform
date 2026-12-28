using System.Globalization;
using NodaTime;
using Salon.Services.Localization;

namespace Salon.Services.Formatting;

/// <summary>How the desk's pages say that a day is past the year it can book (ADR 0171): the same words on every one of them.</summary>
public static class DeskReachText
{
    /// <summary>"You can book up to a year ahead, until Tuesday 28 December 2027. Choose an earlier day."</summary>
    public static string TooFar(ILocalizationService localizer, LocalDate lastDay, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(culture);
        return localizer.Format("Appointments.TooFarAhead", lastDay.ToDayHeading(culture));
    }
}