using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using NodaTime;
using Salon.Core.Appointments;
using Salon.Core.Cqrs;
using Salon.Core.Identity;
using Salon.Services.Appointments;
using Salon.Services.Formatting;
using Salon.Services.Localization;
using Salon.Web.Framework.Controllers;
using Salon.Web.Framework.Mvc;

namespace Salon.Web.Features.Appointments.UndoNoShow;

/// <summary>
/// Takes back a no-show marked by mistake (ADR 0161). A refusal surfaces as <see cref="NoShowUndoRefusedException"/>, so
/// the pipeline's transaction goes back whole; another salon's id as <see cref="AppointmentNotFoundException"/>.
/// </summary>
/// <param name="ByUserId">The signed-in user (the <c>sub</c> claim), recorded on the history row and on a waiver.</param>
public sealed record UndoNoShowCommand(Guid AppointmentId, Guid? ByUserId) : ICommand<UndoNoShowResult>;

/// <param name="Day">The visit's day in the salon's zone, where the desk goes back to.</param>
/// <param name="AlsoBooked">Another visit the client has at the same time by now (ADR 0135): allowed, but said.</param>
public sealed record UndoNoShowResult(LocalDate Day, AppointmentStatus Status, bool FeeWaived, UndoNoShowOverlap? AlsoBooked);

public sealed record UndoNoShowOverlap(string ClientName, string ServiceName, string StaffName, LocalTime Start);

/// <summary>The day of a visit, for the way back after a refusal; null when the salon has no such visit.</summary>
public sealed record VisitDayQuery(Guid AppointmentId) : IQuery<LocalDate?>;

/// <summary>
/// <c>POST /admin/appointments/{id}/undo-no-show</c> (ADR 0161), posted from the day list and the visit's card. Tenant only,
/// with the permissions that marking a no-show asks for: <see cref="Permissions.BookingsManage"/> and
/// <see cref="Permissions.ClientsView"/>. Goes back to the day with what was done, or why it was not.
/// </summary>
[RequireTenant]
[RequirePermission(Permissions.BookingsManage)]
[RequirePermission(Permissions.ClientsView)]
[Route("admin/appointments/{id:guid}/undo-no-show")]
public sealed class UndoNoShowController(IDispatcher dispatcher, ILocalizationService localizer) : SalonControllerBase
{
    /// <summary>The day list; the DayList slice owns the route.</summary>
    public const string DayListPath = "/admin/appointments";

    [HttpPost("")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Undo(Guid id, CancellationToken cancellationToken)
    {
        UndoNoShowResult result;
        try
        {
            result = await dispatcher.SendAsync(new UndoNoShowCommand(id, CurrentUserId()), cancellationToken);
        }
        catch (AppointmentNotFoundException)
        {
            // Another salon's id looks the same as a missing one (tenant filter).
            return NotFound();
        }
        catch (NoShowUndoRefusedException ex)
        {
            if (await dispatcher.SendAsync(new VisitDayQuery(id), cancellationToken) is not { } day)
            {
                return NotFound();
            }

            SetProblem(localizer[$"Appointments.NoShow.Undo.Refused.{ex.Refusal}"]);
            return Redirect(DayPath(day));
        }

        SetFlash(localizer.Format(
            result.FeeWaived ? "Appointments.NoShow.Undo.DoneFeeWaived" : "Appointments.NoShow.Undo.Done",
            localizer[$"Appointments.Status.{result.Status}"]));
        if (result.AlsoBooked is { } also)
        {
            SetNotice(localizer.Format("Appointments.Book.AlsoBooked", also.ClientName, also.ServiceName, also.StaffName, also.Start.ToShortTime(CultureInfo.CurrentCulture)));
        }

        return Redirect(DayPath(result.Day));
    }

    private static string DayPath(LocalDate day) => $"{DayListPath}?date={day.ToIso()}";

    private Guid? CurrentUserId() => Guid.TryParse(User.FindFirstValue(UserClaimTypes.Subject), out var id) ? id : null;
}