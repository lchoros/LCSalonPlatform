using System.Globalization;
using NodaTime;
using Salon.Core.Cqrs;
using Salon.Services.Formatting;

namespace Salon.Web.Features.Appointments.Calendar;

/// <summary>
/// A time kept for a waiting client (ADR 0065, ADR 0069) opened from the calendar, the way a visit's block opens its
/// card (ADR 0126): for whom, what, until when, and the question that lets it go. A query: no transaction, tenant
/// required. Null when the salon has no such time still kept (another salon's id, one let go, one whose minutes ran out).
/// </summary>
public sealed record KeptTimeCardQuery(Guid OfferId) : IQuery<KeptTimeCard?>;

/// <summary>The kept time in the salon's zone.</summary>
/// <param name="Day">The local day of the kept time.</param>
/// <param name="HeldUntil">When the hold ends, local to the salon.</param>
/// <param name="EndsToday">Whether the hold ends on the salon's today; otherwise its day is shown with the time.</param>
public sealed record KeptTimeCard(
    Guid OfferId,
    LocalDate Day,
    LocalTime Start,
    LocalTime End,
    LocalDateTime HeldUntil,
    bool EndsToday,
    string ClientName,
    string ServiceName,
    string StaffName)
{
    /// <summary>"15:30" when the hold ends today, "Thu 20 Nov, 15:30" otherwise.</summary>
    public string Until(CultureInfo culture)
        => EndsToday ? HeldUntil.TimeOfDay.ToShortTime(culture) : $"{HeldUntil.Date.ToString("ddd d MMM", culture)}, {HeldUntil.TimeOfDay.ToShortTime(culture)}";
}

/// <summary>The card with the view of the calendar it was opened from, which the back link and the release return to.</summary>
/// <param name="View">Day or week, as the calendar showed it.</param>
/// <param name="Day">The day the calendar showed.</param>
/// <param name="StaffId">The person the calendar was narrowed to; null for everybody.</param>
public sealed record KeptTimeCardViewModel(KeptTimeCard Card, CalendarView View, LocalDate Day, Guid? StaffId)
{
    /// <summary>The calendar as it was.</summary>
    public string BackPath => CalendarController.Path(View, Day, StaffId);

    public string ReleasePath => CalendarController.ReleaseKeptPath(Card.OfferId);

    /// <summary>The day list of the kept time's day, where the desk sees it among the day's visits (ADR 0069).</summary>
    public string DayListPath => CalendarController.DayListDayPath(Card.Day);

    /// <summary>The view as the release form carries it back.</summary>
    public string ViewSegment => CalendarController.ViewSegment(View);
}