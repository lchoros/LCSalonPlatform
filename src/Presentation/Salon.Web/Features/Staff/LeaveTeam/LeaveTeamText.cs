using System.Globalization;
using NodaTime;
using Salon.Services.Formatting;
using Salon.Services.Localization;
using Salon.Services.Staff;

namespace Salon.Web.Features.Staff.LeaveTeam;

/// <summary>The sentences of the leaving page that are put together (ADR 0162, ADR 0043): kept out of the view.</summary>
public static class LeaveTeamText
{
    /// <summary>"Wed 9 Dec 2026, 14:30".</summary>
    public static string When(LocalDateTime start, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        return $"{start.Date.ToString("ddd d MMM yyyy", culture)}, {start.TimeOfDay.ToShortTime(culture)}";
    }

    /// <summary>The confirmation: they no longer work here, their login is off, and how many visits still name them.</summary>
    public static string Done(ILocalizationService localizer, LeavingPerson person, bool loginSwitchedOff)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(person);
        List<string> sentences = [localizer.Format("Staff.Leaving.Done", person.DisplayName)];
        if (loginSwitchedOff)
        {
            sentences.Add(localizer["Staff.Leaving.Done.LoginOff"]);
        }

        if (person.VisitCount > 0)
        {
            sentences.Add(localizer.Plural("Staff.Leaving.Visits.Left", person.VisitCount, person.DisplayName));
        }

        return string.Join(' ', sentences);
    }
}
