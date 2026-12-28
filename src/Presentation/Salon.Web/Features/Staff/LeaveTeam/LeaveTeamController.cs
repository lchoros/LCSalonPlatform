using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Salon.Core.Cqrs;
using Salon.Core.Identity;
using Salon.Services.Localization;
using Salon.Services.Staff;
using Salon.Web.Framework.Controllers;
using Salon.Web.Framework.Mvc;

namespace Salon.Web.Features.Staff.LeaveTeam;

/// <summary>
/// <c>/admin/staff/{id}/leaving</c> (ADR 0162), for signed-in users with <see cref="Permissions.StaffManage"/>: the one
/// way to make a person inactive. It shows their login and the visits still booked with them; confirming makes them
/// inactive and switches the login off when that box is ticked. The box needs <see cref="Permissions.SettingsManage"/>,
/// as the team page does (ADR 0076): without it the page says who can, and a posted login is refused before anything
/// changes. For somebody already inactive the same page shows what is still left.
/// </summary>
[RequireTenant]
[RequirePermission(Permissions.StaffManage)]
[Route("admin/staff/{id:guid}/leaving")]
public sealed class LeaveTeamController(IDispatcher dispatcher, ILocalizationService localizer) : SalonControllerBase
{
    /// <summary>The staff list; the ListStaff slice owns the route.</summary>
    public const string StaffPath = "/admin/staff";

    /// <summary>The waiting list; the Waitlist slice owns the route.</summary>
    public const string WaitlistPath = "/admin/appointments/waitlist";

    /// <summary>The card of one visit, where it is moved or cancelled; the Calendar slice owns the route.</summary>
    public static string CardPath(Guid appointmentId) => $"/admin/appointments/calendar/{appointmentId}";

    [HttpGet("")]
    public async Task<IActionResult> Index(Guid id, CancellationToken cancellationToken)
        => await PageAsync(id, null, cancellationToken);

    [HttpPost("")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Confirm(Guid id, Guid? switchOffLogin, CancellationToken cancellationToken)
    {
        // A login that cannot be read is not "leave the login on": nothing is done rather than half of it.
        if (!ModelState.IsValid)
        {
            return BadRequest();
        }

        if (switchOffLogin is not null && !MayManageLogins)
        {
            return Forbid();
        }

        switch (await dispatcher.SendAsync(new LeaveTeamCommand(id, switchOffLogin), cancellationToken))
        {
            case null:
                return NotFound();
            case LoginSwitchOff.LastOwner:
                return await PageAsync(id, localizer["Staff.Leaving.Problem.LastOwner"], cancellationToken);
            case LoginSwitchOff.NotTheirs:
                return await PageAsync(id, localizer["Staff.Leaving.Problem.NotTheirs"], cancellationToken);
        }

        if (await dispatcher.SendAsync(new LeaveTeamQuery(id), cancellationToken) is { } left)
        {
            SetFlash(LeaveTeamText.Done(localizer, left, loginSwitchedOff: switchOffLogin is not null));
        }

        return Redirect(StaffPath);
    }

    private bool MayManageLogins => User.HasClaim(UserClaimTypes.Permission, Permissions.SettingsManage);

    private async Task<IActionResult> PageAsync(Guid id, string? problem, CancellationToken cancellationToken)
    {
        var person = await dispatcher.SendAsync(new LeaveTeamQuery(id), cancellationToken);
        if (person is null)
        {
            return NotFound();
        }

        var ownLogin = Guid.TryParse(User.FindFirstValue(UserClaimTypes.Subject), out var userId) && person.Login?.Id == userId;
        return View("Index", new LeaveTeamViewModel(person, MayManageLogins, ownLogin, TakeFlash(), problem));
    }
}

/// <param name="MayManageLogins">Whether the reader may switch a login off.</param>
/// <param name="IsOwnLogin">The login is the one the reader is signed in with: offered, but never ticked for them.</param>
/// <param name="Flash">What the previous request left to say, if anything.</param>
/// <param name="Problem">Why the last confirmation was refused, if it was.</param>
public sealed record LeaveTeamViewModel(LeavingPerson Person, bool MayManageLogins, bool IsOwnLogin, string? Flash, string? Problem)
{
    public bool CanSwitchOff => MayManageLogins && Person.Login is { IsOn: true, IsLastOwner: false };

    /// <summary>For somebody already inactive only the login may be left to do.</summary>
    public bool HasSomethingToConfirm => Person.IsActive || CanSwitchOff;
}
