using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Salon.Core.Identity;
using Salon.Web.Framework.Controllers;
using Salon.Web.Framework.Mvc;

namespace Salon.Web.Features.Identity.Denied;

/// <summary>
/// Where the cookie handler sends a signed-in user who lacks a permission; the page itself answers 403. A member of the
/// team is offered the way back to the dashboard, which every role opens (ADR 0084, follow-up 2026-12-09); anybody
/// else keeps the way to the services.
/// </summary>
[RequireTenant]
[Route("account")]
public sealed class DeniedController : SalonControllerBase
{
    /// <summary>The dashboard; the Dashboard slice owns the route and gates it on <see cref="Permissions.BookingsManage"/>.</summary>
    public const string DashboardPath = "/admin";

    /// <summary>The salon's services, where a client starts a booking; the Booking slice owns the route.</summary>
    public const string ServicesPath = "/book";

    [HttpGet("denied")]
    public IActionResult Denied()
    {
        // The dashboard's own gate decides, so the button never leads onto a second refusal.
        var forTeam = User.HasClaim(UserClaimTypes.Permission, Permissions.BookingsManage);
        var view = View(new DeniedViewModel(forTeam, forTeam ? DashboardPath : ServicesPath));
        view.StatusCode = StatusCodes.Status403Forbidden;
        return view;
    }
}

/// <param name="ForTeam">A signed-in member of the salon's team, who may open the dashboard.</param>
/// <param name="BackPath">Where the page's button leads.</param>
public sealed record DeniedViewModel(bool ForTeam, string BackPath);