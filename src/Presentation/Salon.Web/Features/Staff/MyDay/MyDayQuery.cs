using NodaTime;
using Salon.Core.Appointments;
using Salon.Core.Cqrs;
using Salon.Core.Settings;
using Salon.Core.Staff;

namespace Salon.Web.Features.Staff.MyDay;

/// <summary>
/// One day of the person the signed-in login belongs to (ADR 0125). The query names no person on purpose: the handler
/// takes the person from the login's link and from nowhere else, so no address or form can show somebody else's day.
/// Null when the login belongs to nobody. A query: no transaction, tenant required.
/// </summary>
/// <param name="Date">The day asked for; null is today in the salon's zone. Outside the window it is the nearest edge.</param>
/// <param name="SeesVisitCards">May open a visit's card (<c>Clients.View</c>, as the dashboard decides it): each visit links to it.</param>
public sealed record MyDayQuery(LocalDate? Date, bool SeesVisitCards) : IQuery<MyDayModel?>;

/// <param name="PersonName">Whose day it is.</param>
/// <param name="Day">The local day shown.</param>
/// <param name="IsToday">Whether that is the salon's today.</param>
/// <param name="PreviousPath">The day before; null at the edge of the window.</param>
/// <param name="NextPath">The day after; null at the edge of the window.</param>
/// <param name="TodayPath">Back to today.</param>
/// <param name="Visits">The person's visits that start on the day and were not cancelled, in time order.</param>
/// <param name="Week">Monday to Sunday of the day's week: the person's rota and any time off.</param>
/// <param name="TimeOff">The person's time off that has not ended yet, soonest first, at most <see cref="TimeOffShown"/>.</param>
/// <param name="MoreTimeOff">How many more entries there are beyond those listed.</param>
public sealed record MyDayModel(
    string PersonName,
    LocalDate Day,
    bool IsToday,
    string? PreviousPath,
    string? NextPath,
    string TodayPath,
    IReadOnlyList<MyVisit> Visits,
    IReadOnlyList<MyWeekDay> Week,
    IReadOnlyList<MyTimeOff> TimeOff,
    int MoreTimeOff)
{
    /// <summary>How far back a person may look: a fortnight answers "who did I see last Tuesday".</summary>
    public const int DaysBack = 14;

    /// <summary>How far ahead a person may look: as far as the desk books (ADR 0171), so no visit of theirs is out of sight.</summary>
    public const int DaysAhead = BookingSettings.DeskAdvanceDays;

    public const int TimeOffShown = 10;
}

/// <summary>
/// One visit as the person treating the client sees it: when, how long, what, the client's name and where it stands.
/// Nothing to reach the client by, nothing they told the salon, no money.
/// </summary>
/// <param name="Start">Local to the salon.</param>
/// <param name="End">Local to the salon.</param>
/// <param name="CardPath">The visit's card; null for a login that may not open it.</param>
public sealed record MyVisit(Guid Id, LocalTime Start, LocalTime End, int Minutes, string ServiceName, string ClientName, AppointmentStatus Status, string? CardPath)
{
    /// <summary>The visit's processing gap in the salon's time (ADR 0135): the person is free then; null when it has none.</summary>
    public (LocalTime Start, LocalTime End)? Gap { get; init; }
}

/// <param name="Hours">The rota of that weekday, in start order; empty when the person does not work that day.</param>
/// <param name="Off">Time off on that date, if any.</param>
/// <param name="IsShownDay">The day the page is about.</param>
public sealed record MyWeekDay(LocalDate Date, IReadOnlyList<TimeRange> Hours, MyTimeOff? Off, bool IsShownDay);

/// <param name="Start">Null for whole days.</param>
/// <param name="End">Null for whole days.</param>
public sealed record MyTimeOff(LocalDate From, LocalDate To, LocalTime? Start, LocalTime? End)
{
    public bool IsWholeDay => Start is null || End is null;
}