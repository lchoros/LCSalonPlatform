using Microsoft.AspNetCore.Mvc;
using NodaTime;
using NodaTime.Text;
using Salon.Core.Cqrs;
using Salon.Core.Identity;
using Salon.Services.Formatting;
using Salon.Web.Framework.Controllers;
using Salon.Web.Framework.Mvc;

namespace Salon.Web.Features.Staff.MyDay;

/// <summary>
/// <c>/admin/my-day?date=YYYY-MM-DD</c> (ADR 0125): the day of the person the signed-in login belongs to — their own
/// visits with each client's name, their hours that week and their coming time off. Read only: GET and nothing else.
/// Tenant only, for any login with <see cref="Permissions.BookingsManage"/> (every role) that belongs to a person; the
/// owner who also cuts hair has one too. A login that belongs to nobody gets a friendly page, not an error. The person
/// is never taken from the address: there is no parameter that could name one.
/// </summary>
[RequireTenant]
[RequirePermission(Permissions.BookingsManage)]
[Route("admin/my-day")]
public sealed class MyDayController(IDispatcher dispatcher) : SalonControllerBase
{
    public const string Path = "/admin/my-day";

    /// <summary>Where a login that belongs to nobody goes back to: the dashboard, which every role may open.</summary>
    public const string DashboardPath = "/admin";

    public static string DayPath(LocalDate day) => $"{Path}?date={day.ToIso()}";

    /// <summary>The card of one visit; the Calendar slice owns the route.</summary>
    public static string CardPath(Guid appointmentId) => $"/admin/appointments/calendar/{appointmentId}";

    [HttpGet("")]
    public async Task<IActionResult> Index(string? date, CancellationToken cancellationToken)
    {
        // An address the page cannot read is today, like the day list's.
        var day = date is { Length: > 0 } && LocalDatePattern.Iso.Parse(date) is { Success: true } parsed ? parsed.Value : (LocalDate?)null;
        var model = await dispatcher.SendAsync(new MyDayQuery(day, User.HasClaim(UserClaimTypes.Permission, Permissions.ClientsView)), cancellationToken);
        return model is null ? View("NotLinked", DashboardPath) : View(model);
    }
}