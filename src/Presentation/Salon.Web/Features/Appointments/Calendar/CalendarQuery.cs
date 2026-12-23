using NodaTime;
using Salon.Core.Appointments;
using Salon.Core.Cqrs;
using Salon.Core.Staff;
using Salon.Services.Appointments;

namespace Salon.Web.Features.Appointments.Calendar;

/// <summary>
/// The server-rendered admin calendar (ADR 0016): a day (one column per bookable staff member, or one person when
/// filtered) or a Monday-to-Sunday week of one person, as a 15-minute timetable with every active appointment placed by
/// <see cref="CalendarLayout"/>. Times are in the salon's zone. A query: no transaction, tenant required.
/// </summary>
/// <param name="Date">The day shown (day view) or any day of the week shown (week view); null means today in the salon's zone.</param>
/// <param name="StaffMemberId">Day view: the filter, null for everyone. Week view: whose week; null means the first bookable person.</param>
public sealed record CalendarQuery(CalendarView View, LocalDate? Date, Guid? StaffMemberId) : IQuery<CalendarBoard>;

public enum CalendarView
{
    Day,
    Week,
}

/// <param name="Day">The anchor day (the day shown, or the day inside the week that was asked for).</param>
/// <param name="From">First day on the board (the Monday in week view).</param>
/// <param name="To">Last day on the board (the Sunday in week view).</param>
/// <param name="Staff">Bookable staff in display order, plus anyone else with a visit on the board; the chips.</param>
/// <param name="SelectedStaffId">The chip that is on; null is "All" (day view only).</param>
/// <param name="Grid">The rows to draw, shared by every column.</param>
/// <param name="Columns">One per staff member (day view) or per day (week view), in order.</param>
public sealed record CalendarBoard(
    CalendarView View,
    LocalDate Day,
    LocalDate From,
    LocalDate To,
    IReadOnlyList<CalendarStaff> Staff,
    Guid? SelectedStaffId,
    GridRange Grid,
    IReadOnlyList<CalendarColumn> Columns);

public sealed record CalendarStaff(Guid Id, string DisplayName, string Colour);

/// <param name="Date">The local day of the column.</param>
/// <param name="WorkingRanges">The person's rota for that weekday; rows outside are shaded.</param>
/// <param name="Blocks">Active appointments, already positioned, in start order; a visit with a gap is one block per active part (ADR 0135).</param>
/// <param name="Kept">Times kept for a waiting client right now (ADR 0069), positioned beside the visits, in start order.</param>
/// <param name="Gaps">The processing gaps of the visits in <paramref name="Blocks"/>: free time for the person, drawn under the visits.</param>
public sealed record CalendarColumn(LocalDate Date, CalendarStaff Staff, IReadOnlyList<TimeRange> WorkingRanges, IReadOnlyList<CalendarBlock> Blocks, IReadOnlyList<CalendarKeptBlock> Kept, IReadOnlyList<CalendarGap> Gaps)
{
    /// <summary>Each visit once, in start order: the phone's list names a visit, not its parts.</summary>
    public IEnumerable<CalendarBlock> Visits => Blocks.Where(b => b.Part is not { Number: > 1 });
}

/// <summary>One appointment on the grid; <see cref="Row"/>, <see cref="Span"/>, <see cref="Lane"/> and <see cref="Lanes"/> come from <see cref="CalendarLayout.Position"/>.</summary>
/// <param name="Start">The visit's start (not the part's): the title, the phone list and the card speak of the whole visit.</param>
/// <param name="End">The visit's end.</param>
/// <param name="Part">Set for a visit with a processing gap (ADR 0135): which active part this block is; null for a whole visit.</param>
public sealed record CalendarBlock(
    Guid Id,
    LocalTime Start,
    LocalTime End,
    string ClientFirstName,
    string ServiceName,
    AppointmentStatus Status,
    int Row,
    int Span,
    int Lane,
    int Lanes,
    CalendarVisitPart? Part = null)
{
    /// <summary>The time the block itself begins: the part's start, or the visit's for a whole visit.</summary>
    public LocalTime ShownStart => Part?.Start ?? Start;

    /// <summary>"1/2" and "2/2" are drawn only when the visit really is in two parts on the grid.</summary>
    public bool IsSplit => Part is { Of: > 1 };
}

/// <summary>
/// An active part of a visit with a processing gap (ADR 0135). <see cref="VisitRow"/> and <see cref="VisitSpan"/> are the
/// whole visit's place on the grid, so a drag of either part proposes a new start for the visit, never for the part.
/// </summary>
/// <param name="Number">1 for the part before the gap, 2 for the part after it.</param>
/// <param name="Of">How many active parts the visit has on the grid: 2, or 1 when its gap sits at its very start or end.</param>
public sealed record CalendarVisitPart(int Number, int Of, LocalTime Start, LocalTime GapStart, LocalTime GapEnd, int VisitRow, int VisitSpan);

/// <summary>
/// A visit's processing gap on the grid (ADR 0135): the client is still in the salon, the person is free. Not laid out in
/// lanes, so another visit sits on top of it at full width; what shows of it leads to the desk's booking form.
/// </summary>
public sealed record CalendarGap(Guid AppointmentId, LocalTime Start, LocalTime End, string ClientFirstName, int Row, int Span);

/// <summary>
/// A freed time kept off the booking pages for the waiting client who was told about it (ADR 0065, ADR 0069), placed on
/// the grid like a visit. Its own card says until when and lets it go (ADR 0126).
/// </summary>
public sealed record CalendarKeptBlock(
    Guid OfferId,
    LocalTime Start,
    LocalTime End,
    string ClientFirstName,
    string ServiceName,
    int Row,
    int Span,
    int Lane,
    int Lanes);

/// <param name="Flash">Confirmation left by the previous request (post-redirect-get), if any.</param>
public sealed record CalendarViewModel(CalendarBoard Board, string? Flash)
{
    /// <summary>A warning about what was just done anyway (ADR 0135), already localized; shown under the confirmation.</summary>
    public string? Notice { get; init; }

    /// <summary>The stamp of what this page draws (<see cref="CalendarStamp"/>, ADR 0147).</summary>
    public string Stamp { get; init; } = string.Empty;
}