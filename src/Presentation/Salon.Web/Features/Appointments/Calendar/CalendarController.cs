using System.Globalization;
using System.Security.Claims;
using FluentValidation;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using NodaTime;
using NodaTime.Text;
using Salon.Core.Cqrs;
using Salon.Core.Identity;
using Salon.Services.Appointments;
using Salon.Services.Formatting;
using Salon.Services.Localization;
using Salon.Web.Framework.Controllers;
using Salon.Web.Framework.Mvc;

namespace Salon.Web.Features.Appointments.Calendar;

/// <summary>
/// The admin calendar (ADR 0016) at <c>/admin/appointments/calendar?view=day|week&amp;date=YYYY-MM-DD&amp;staff=</c>, the
/// appointment card at <c>/admin/appointments/calendar/{id}</c> and its move form, <c>POST .../{id}/move</c>. Everything
/// is server-rendered: navigation is plain links, the free times are small POST forms. Tenant only, for signed-in users with
/// <see cref="Permissions.BookingsManage"/> and <see cref="Permissions.ClientsView"/> (the grid shows client names,
/// ADR 0009, ADR 0011). A successful move lands on the calendar of the new day with a confirmation; a slot taken meanwhile
/// re-renders the card with a message and fresh times (ADR 0012). A time kept for a waiting client opens its own card at
/// <c>.../kept/{offerId}</c>, whose question lets it go with <c>POST .../kept/{offerId}/release</c> and comes back to the
/// same view of the calendar (ADR 0126); another salon's offer is a missing one.
/// </summary>
[RequireTenant]
[RequirePermission(Permissions.BookingsManage)]
[RequirePermission(Permissions.ClientsView)]
[Route("admin/appointments/calendar")]
public sealed class CalendarController(IDispatcher dispatcher, ILocalizationService localizer) : SalonControllerBase
{
    public const string CalendarPath = "/admin/appointments/calendar";

    /// <summary>The day list, which also owns the status-change routes the card posts to.</summary>
    public const string DayListPath = "/admin/appointments";

    [HttpGet("")]
    public async Task<IActionResult> Index(string? view, string? date, Guid? staff, CancellationToken cancellationToken)
    {
        var board = await dispatcher.SendAsync(new CalendarQuery(ParseView(view), ParseDate(date), staff), cancellationToken);
        return View(new CalendarViewModel(board, TakeFlash()) { Notice = TakeNotice(), Stamp = CalendarStamp.Of(board) });
    }

    /// <summary>
    /// What the diary at this address draws, as a short stamp (ADR 0147). An open diary asks every half minute and reloads
    /// when the answer differs from the stamp it was drawn with. Never cached: a stale answer would hide a new booking.
    /// </summary>
    [HttpGet("stamp")]
    public async Task<IActionResult> Stamp(string? view, string? date, Guid? staff, CancellationToken cancellationToken)
    {
        var board = await dispatcher.SendAsync(new CalendarQuery(ParseView(view), ParseDate(date), staff), cancellationToken);
        Response.Headers.CacheControl = "no-store";
        return Content(CalendarStamp.Of(board), "text/plain");
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Card(Guid id, Guid? staffId, string? date, string? start, CancellationToken cancellationToken)
    {
        try
        {
            var card = await dispatcher.SendAsync(new AppointmentCardQuery(id, staffId, ParseDate(date), ParseStart(start)), cancellationToken);
            return View(new AppointmentCardViewModel(card, null));
        }
        catch (AppointmentNotFoundException)
        {
            // Another salon's id looks the same as a missing one (tenant filter).
            return NotFound();
        }
    }

    /// <summary>
    /// A kept time's card (ADR 0126), opened from its block with the calendar's view in the address so that the back link
    /// and the release return to it. Another salon's offer, one let go and one whose minutes ran out are all a 404.
    /// </summary>
    [HttpGet("kept/{offerId:guid}")]
    public async Task<IActionResult> Kept(Guid offerId, string? view, string? date, Guid? staff, CancellationToken cancellationToken)
    {
        var card = await dispatcher.SendAsync(new KeptTimeCardQuery(offerId), cancellationToken);
        return card is null ? NotFound() : View(new KeptTimeCardViewModel(card, ParseView(view), ParseDate(date) ?? card.Day, staff));
    }

    /// <summary>
    /// The "Yes" of the kept time's question (ADR 0126): the time is on the booking pages again, and the desk is back on
    /// the calendar as it was. Only a well-formed day and person are put in the address, so the form cannot send the
    /// desk anywhere else.
    /// </summary>
    [HttpPost("kept/{offerId:guid}/release")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ReleaseKept(Guid offerId, [FromForm] string? view, [FromForm] string? date, [FromForm] string? staff, CancellationToken cancellationToken)
    {
        if (!await dispatcher.SendAsync(new ReleaseKeptTimeCommand(offerId, CurrentUserId()), cancellationToken))
        {
            return NotFound();
        }

        SetFlash(localizer["Appointments.Waitlist.Held.Released"]);
        var calendarView = ParseView(view);
        Guid? person = Guid.TryParse(staff, out var staffId) ? staffId : null;
        return Redirect(ParseDate(date) is { } day ? Path(calendarView, day, person) : TodayPath(calendarView, person));
    }

    [HttpPost("{id:guid}/move")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Move(Guid id, Guid? staffMemberId, string? start, string? date, CancellationToken cancellationToken)
    {
        var command = new MoveAppointmentCommand(id, staffMemberId, start, date, CurrentUserId());
        MoveAppointmentResult result;
        try
        {
            result = await dispatcher.SendAsync(command, cancellationToken);
        }
        catch (ValidationException ex)
        {
            ModelState.AddValidationFailures(ex.Errors);
            return await RenderCardAgainAsync(command, null, cancellationToken);
        }
        catch (AppointmentNotFoundException)
        {
            return NotFound();
        }
        catch (AppointmentNotActiveException)
        {
            return await RenderCardAgainAsync(command, localizer["Appointments.Calendar.Move.NotActive"], cancellationToken);
        }
        catch (TooFarAheadException ex)
        {
            return await RenderCardAgainAsync(command, DeskReachText.TooFar(localizer, ex.LastDay, CultureInfo.CurrentCulture), cancellationToken);
        }
        catch (SlotNoLongerAvailableException)
        {
            return await RenderCardAgainAsync(command, localizer["Appointments.Calendar.Move.SlotTaken"], cancellationToken);
        }
        catch (InvalidOperationException)
        {
            // The service went inactive or the staff member stopped being bookable between the card and the post.
            return await RenderCardAgainAsync(command, localizer["Appointments.Calendar.Move.Unavailable"], cancellationToken);
        }

        var culture = CultureInfo.CurrentCulture;
        SetFlash(localizer.Format(
            "Appointments.Calendar.Move.Moved",
            result.ClientName,
            result.Start.Date.ToString("d", culture),
            result.Start.TimeOfDay.ToString("t", culture),
            result.StaffName));
        WarnIfAlsoBooked(result);
        return Redirect(Path(CalendarView.Day, result.Start.Date, result.StaffMemberId));
    }

    /// <summary>
    /// The drop of a dragged block (ADR 0086): 204 with the confirmation queued for the reload, or 409 with one
    /// localized sentence the script shows while the block slides back. The same command and the same checks as the
    /// card's move — the browser only proposes, the booking service decides.
    /// </summary>
    [HttpPost("{id:guid}/drop")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Drop(Guid id, Guid? staffMemberId, string? date, int? minute, CancellationToken cancellationToken)
    {
        if (minute is null)
        {
            return Refused(localizer["Appointments.Calendar.Move.Validation.StartInvalid"]);
        }

        MoveAppointmentResult result;
        try
        {
            result = await dispatcher.SendAsync(new MoveAppointmentCommand(id, staffMemberId, null, date, CurrentUserId(), minute), cancellationToken);
        }
        catch (ValidationException ex)
        {
            return Refused(ex.Errors.FirstOrDefault()?.ErrorMessage ?? localizer["Appointments.Calendar.Move.Unavailable"]);
        }
        catch (AppointmentNotFoundException)
        {
            return NotFound();
        }
        catch (AppointmentNotActiveException)
        {
            return Refused(localizer["Appointments.Calendar.Move.NotActive"]);
        }
        catch (TooFarAheadException ex)
        {
            return Refused(DeskReachText.TooFar(localizer, ex.LastDay, CultureInfo.CurrentCulture));
        }
        catch (SlotNoLongerAvailableException)
        {
            return Refused(localizer["Appointments.Calendar.Drag.NotFree"]);
        }
        catch (InvalidOperationException)
        {
            return Refused(localizer["Appointments.Calendar.Move.Unavailable"]);
        }

        var culture = CultureInfo.CurrentCulture;
        SetFlash(localizer.Format(
            "Appointments.Calendar.Move.Moved",
            result.ClientName,
            result.Start.Date.ToString("d", culture),
            result.Start.TimeOfDay.ToString("t", culture),
            result.StaffName));
        WarnIfAlsoBooked(result);
        return NoContent();
    }

    /// <summary>The desk moved a visit over another of the same client's (ADR 0135): allowed, and said under the confirmation.</summary>
    private void WarnIfAlsoBooked(MoveAppointmentResult result)
    {
        if (result.AlsoBooked is { } also)
        {
            SetNotice(localizer.Format("Appointments.Book.AlsoBooked", result.ClientName, also.ServiceName, also.StaffName, also.Start.ToString("t", CultureInfo.CurrentCulture)));
        }
    }

    private static ContentResult Refused(string message)
        => new() { StatusCode = StatusCodes.Status409Conflict, Content = message, ContentType = "text/plain; charset=utf-8" };

    /// <summary>The calendar for <paramref name="view"/> on <paramref name="day"/>; <paramref name="staff"/> null is "All" (day) or the first person (week).</summary>
    public static string Path(CalendarView view, LocalDate day, Guid? staff)
        => $"{CalendarPath}?view={ViewSegment(view)}&date={LocalDatePattern.Iso.Format(day)}{StaffQuery(staff)}";

    /// <summary>Where the diary showing <paramref name="board"/> asks for its stamp again (ADR 0147): the same view, day and person.</summary>
    public static string StampPath(CalendarBoard board)
    {
        ArgumentNullException.ThrowIfNull(board);
        return $"{CalendarPath}/stamp?view={ViewSegment(board.View)}&date={board.Day.ToIso()}{StaffQuery(board.SelectedStaffId)}";
    }

    /// <summary>The day list of one day, where a kept time says until when and can be let go (ADR 0069).</summary>
    public static string DayListDayPath(LocalDate day) => $"{DayListPath}?date={day.ToIso()}";

    /// <summary>The calendar for <paramref name="view"/> on today in the salon's zone (the handler decides what "today" is).</summary>
    public static string TodayPath(CalendarView view, Guid? staff) => $"{CalendarPath}?view={ViewSegment(view)}{StaffQuery(staff)}";

    /// <summary>The desk's booking form for the person and day of a visit's processing gap, naming the visit so the form marks the
    /// times inside the gap (ADR 0146).</summary>
    public static string GapBookingPath(LocalDate day, Guid staffId, Guid appointmentId)
        => $"{DayListPath}/new?date={day.ToIso()}&staffId={staffId}&gap={appointmentId}";

    /// <summary>A kept time's card (ADR 0126), with the view of the calendar it is opened from.</summary>
    public static string KeptPath(Guid offerId, CalendarView view, LocalDate day, Guid? staff)
        => $"{CalendarPath}/kept/{offerId}?view={ViewSegment(view)}&date={day.ToIso()}{StaffQuery(staff)}";

    /// <summary>Where the kept time's question posts its "Yes" (ADR 0126).</summary>
    public static string ReleaseKeptPath(Guid offerId) => $"{CalendarPath}/kept/{offerId}/release";

    /// <summary>The appointment card, optionally with the move form set to another person and day.</summary>
    public static string CardPath(Guid appointmentId, Guid? staffId = null, LocalDate? date = null)
    {
        var path = $"{CalendarPath}/{appointmentId}";
        var parts = new List<string>();
        if (staffId is { } staff)
        {
            parts.Add($"staffId={staff}");
        }

        if (date is { } day)
        {
            parts.Add($"date={LocalDatePattern.Iso.Format(day)}");
        }

        return parts.Count == 0 ? path : $"{path}?{string.Join("&", parts)}";
    }

    public static string ViewSegment(CalendarView view) => view == CalendarView.Week ? "week" : "day";

    /// <summary>The same card with fresh times for the person and day the form showed.</summary>
    /// <summary>
    /// The card's change of processing time (ADR 0135 step 5): back to the calendar's day with what changed, or the card
    /// again with why not. The booking service decides, as for a move.
    /// </summary>
    [HttpPost("{id:guid}/gap")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Gap(Guid id, int? minutes, CancellationToken cancellationToken)
    {
        ChangeGapResult result;
        try
        {
            result = await dispatcher.SendAsync(new ChangeGapCommand(id, minutes, CurrentUserId()), cancellationToken);
        }
        catch (ValidationException ex)
        {
            ModelState.AddValidationFailures(ex.Errors);
            return await RenderCardAsync(id, _ => null, cancellationToken);
        }
        catch (AppointmentNotFoundException)
        {
            return NotFound();
        }
        catch (AppointmentNotActiveException)
        {
            return await RenderCardAsync(id, _ => localizer["Appointments.Calendar.Move.NotActive"], cancellationToken);
        }
        catch (SlotNoLongerAvailableException)
        {
            return await RenderCardAsync(id, card => localizer.Format("Appointments.Calendar.Gap.NotFree", card.StaffName), cancellationToken);
        }
        catch (InvalidOperationException)
        {
            // The visit has no gap: the card never offers the change then, so only a hand-made post lands here.
            return await RenderCardAsync(id, _ => localizer["Appointments.Calendar.Gap.NoGap"], cancellationToken);
        }

        SetFlash(localizer.Format("Appointments.Calendar.Gap.Changed", result.ClientName, result.Minutes, result.End.ToString("t", CultureInfo.CurrentCulture)));
        return Redirect(Path(CalendarView.Day, result.Day, result.StaffMemberId));
    }

    /// <summary>The card as it is now, with a message that may name what is on it.</summary>
    private async Task<IActionResult> RenderCardAsync(Guid id, Func<AppointmentCard, string?> error, CancellationToken cancellationToken)
    {
        try
        {
            var card = await dispatcher.SendAsync(new AppointmentCardQuery(id, null, null), cancellationToken);
            return View("Card", new AppointmentCardViewModel(card, error(card)));
        }
        catch (AppointmentNotFoundException)
        {
            return NotFound();
        }
    }

    private async Task<IActionResult> RenderCardAgainAsync(MoveAppointmentCommand command, string? error, CancellationToken cancellationToken)
    {
        try
        {
            var card = await dispatcher.SendAsync(new AppointmentCardQuery(command.AppointmentId, command.StaffMemberId, ParseDate(command.Date)), cancellationToken);
            return View("Card", new AppointmentCardViewModel(card, error));
        }
        catch (AppointmentNotFoundException)
        {
            return NotFound();
        }
    }

    private static string StaffQuery(Guid? staff) => staff is { } id ? $"&staff={id}" : string.Empty;

    private static CalendarView ParseView(string? view)
        => string.Equals(view, "week", StringComparison.OrdinalIgnoreCase) ? CalendarView.Week : CalendarView.Day;

    /// <summary>An absent or unparsable date means today in the salon's zone (the handler decides what "today" is).</summary>
    private static LocalDate? ParseDate(string? iso)
    {
        if (string.IsNullOrWhiteSpace(iso))
        {
            return null;
        }

        var result = LocalDatePattern.Iso.Parse(iso.Trim());
        return result.Success ? result.Value : null;
    }

    /// <summary>The free time tapped on the card; anything unparsable simply selects nothing.</summary>
    private static Instant? ParseStart(string? iso)
    {
        if (string.IsNullOrWhiteSpace(iso))
        {
            return null;
        }

        var result = InstantPattern.ExtendedIso.Parse(iso.Trim());
        return result.Success ? result.Value : null;
    }

    private Guid? CurrentUserId() => Guid.TryParse(User.FindFirstValue(UserClaimTypes.Subject), out var id) ? id : null;
}