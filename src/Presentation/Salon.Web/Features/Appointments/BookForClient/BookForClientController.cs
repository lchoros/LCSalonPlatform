using System.Globalization;
using System.Security.Claims;
using FluentValidation;
using Microsoft.AspNetCore.Mvc;
using NodaTime;
using NodaTime.Text;
using Salon.Core.Cqrs;
using Salon.Core.Identity;
using Salon.Services.Appointments;
using Salon.Services.Formatting;
using Salon.Services.Localization;
using Salon.Web.Framework.Controllers;
using Salon.Web.Framework.Lists;
using Salon.Web.Framework.Mvc;

namespace Salon.Web.Features.Appointments.BookForClient;

/// <summary>
/// The admin "book for a client" page at <c>/admin/appointments/new</c>. One page, plain GET round trips: searching a client,
/// choosing one, picking a service, a staff member (or any) and a date all reload the page with the selection in the query
/// string, and the slot buttons are small POST forms. Tenant only, for signed-in users with
/// <see cref="Permissions.BookingsManage"/> and <see cref="Permissions.ClientsView"/> (the picker shows client details,
/// ADR 0009, ADR 0011). A booked slot lands on that day's list with a confirmation; a slot taken meanwhile re-renders the
/// page with a message and fresh slots (ADR 0012).
/// </summary>
[RequireTenant]
[RequirePermission(Permissions.BookingsManage)]
[RequirePermission(Permissions.ClientsView)]
[Route("admin/appointments")]
public sealed class BookForClientController(IDispatcher dispatcher, ILocalizationService localizer) : SalonControllerBase
{
    public const string FormPath = "/admin/appointments/new";
    private const string ListPath = "/admin/appointments";

    /// <summary>The form with a different client (or none) and the same service, person and day (ADR 0043: addresses are built here, not in the view).</summary>
    public static string FormAddress(BookForClientForm form, Guid? clientId)
    {
        ArgumentNullException.ThrowIfNull(form);
        return ListUrl.Build(
            FormPath,
            ("date", LocalDatePattern.Iso.Format(form.Day)),
            ("clientId", clientId?.ToString()),
            ("serviceId", form.ServiceId?.ToString()),
            ("staffId", form.StaffMemberId?.ToString()),
            ("gap", form.GapOf?.ToString()));
    }

    /// <summary>The same form on another day: where "next free day" leads (ADR 0092).</summary>
    public static string DayAddress(BookForClientForm form, LocalDate day)
    {
        ArgumentNullException.ThrowIfNull(form);
        return ListUrl.Build(
            FormPath,
            ("date", LocalDatePattern.Iso.Format(day)),
            ("clientId", form.Client?.Id.ToString()),
            ("serviceId", form.ServiceId?.ToString()),
            ("staffId", form.StaffMemberId?.ToString()),
            ("gap", form.GapOf?.ToString()));
    }

    [HttpGet("new")]
    public async Task<IActionResult> New(string? q, Guid? clientId, Guid? serviceId, Guid? staffId, string? date, bool asked, Guid? gap, CancellationToken cancellationToken)
    {
        var query = q?.Trim() is { Length: > 0 } text ? text[..Math.Min(text.Length, 100)] : null;
        var form = await dispatcher.SendAsync(new BookForClientFormQuery(query, clientId, serviceId, staffId, ParseDate(date), gap), cancellationToken);
        // "Show times" pressed with no service chosen: the page says what is missing instead of repeating its hint.
        return View(new BookForClientViewModel(form, null) { ServiceMissing = asked && form.ServiceId is null });
    }

    [HttpPost("new")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> New(BookForClientCommand command, Guid? gap, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        command = command with { ByUserId = CurrentUserId() };

        // A value that did not even bind is reported by MVC; the rules themselves run in the pipeline.
        if (!ModelState.IsValid)
        {
            return await RenderAgainAsync(command, gap, null, cancellationToken);
        }

        BookForClientResult result;
        try
        {
            result = await dispatcher.SendAsync(command, cancellationToken);
        }
        catch (ValidationException ex)
        {
            ModelState.AddValidationFailures(ex.Errors);
            return await RenderAgainAsync(command, gap, null, cancellationToken);
        }
        catch (TooFarAheadException ex)
        {
            return await RenderAgainAsync(command, gap, DeskReachText.TooFar(localizer, ex.LastDay, CultureInfo.CurrentCulture), cancellationToken);
        }
        catch (SlotNoLongerAvailableException)
        {
            return await RenderAgainAsync(command, gap, localizer["Appointments.Book.SlotTaken"], cancellationToken);
        }
        catch (InvalidOperationException)
        {
            // The service went inactive or the staff member stopped being bookable between the page and the post.
            return await RenderAgainAsync(command, gap, localizer["Appointments.Book.Unavailable"], cancellationToken);
        }

        var culture = CultureInfo.CurrentCulture;
        SetFlash(localizer.Format("Appointments.Book.Booked", result.ClientName, result.Start.Date.ToString("d", culture), result.Start.TimeOfDay.ToString("t", culture)));
        if (result.AlsoBooked is { } also)
        {
            SetNotice(localizer.Format("Appointments.Book.AlsoBooked", result.ClientName, also.ServiceName, also.StaffName, also.Start.ToString("t", culture)));
        }

        return Redirect($"{ListPath}?date={LocalDatePattern.Iso.Format(result.Start.Date)}");
    }

    /// <summary>The same selection with fresh slots; the chosen client, service, staff (or any), day and gap (ADR 0146) survive the round trip.</summary>
    private async Task<IActionResult> RenderAgainAsync(BookForClientCommand command, Guid? gap, string? error, CancellationToken cancellationToken)
    {
        var form = await dispatcher.SendAsync(
            new BookForClientFormQuery(null, command.ClientId, command.ServiceId, command.AnyStaff ? null : command.StaffMemberId, ParseDate(command.Date), gap),
            cancellationToken);
        return View(new BookForClientViewModel(form, error));
    }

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

    private Guid? CurrentUserId() => Guid.TryParse(User.FindFirstValue(UserClaimTypes.Subject), out var id) ? id : null;
}