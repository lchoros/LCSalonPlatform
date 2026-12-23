using System.Globalization;
using Salon.Services.Formatting;
using Salon.Services.Localization;

namespace Salon.Web.Features.Appointments.BookForClient;

/// <summary>How the booking form says there is nothing free (ADR 0092, ADR 0043): the words, kept out of the view.</summary>
public static class BookForClientText
{
    /// <summary>
    /// The line above the times when the form came from a visit's processing gap (ADR 0146): "Booking into Olivia's
    /// processing time with Anna, 11:00–12:00 (60 min). Times that start inside it are marked." Once a service is chosen
    /// and none of its times starts inside the gap, the second sentence says so instead.
    /// </summary>
    public static string Gap(ILocalizationService localizer, BookForClientForm form, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(form);
        ArgumentNullException.ThrowIfNull(culture);
        var gap = form.Gap ?? throw new InvalidOperationException("The form has no gap to describe.");
        var lead = localizer.Format("Appointments.Book.Gap.Lead", gap.ClientFirstName, gap.StaffName, gap.Start.ToShortTime(culture), gap.End.ToShortTime(culture), gap.Minutes);
        var after = form.ShowSlots && !form.GapFits ? localizer["Appointments.Book.Gap.NoneFits"] : localizer["Appointments.Book.Gap.Marked"];
        return $"{lead} {after}";
    }

    /// <summary>"No free times with Priya Shah on Saturday 28 November 2026." — or without a name under "anyone".</summary>
    public static string NoSlots(ILocalizationService localizer, BookForClientForm form, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(form);
        ArgumentNullException.ThrowIfNull(culture);
        var day = form.Day.ToDayHeading(culture);
        return form.Offering?.StaffName is { Length: > 0 } name
            ? localizer.Format("Appointments.Book.NoSlotsWith", name, day)
            : localizer.Format("Appointments.Book.NoSlotsOn", day);
    }
}