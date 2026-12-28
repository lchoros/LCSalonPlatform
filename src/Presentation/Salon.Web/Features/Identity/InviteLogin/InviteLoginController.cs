using Microsoft.AspNetCore.Mvc;
using Salon.Core.Identity;
using Salon.Services.Identity;
using Salon.Services.Localization;
using Salon.Web.Framework.Controllers;
using Salon.Web.Framework.Mvc;

namespace Salon.Web.Features.Identity.InviteLogin;

/// <summary>
/// "Email a link" and "Send again" on the team page (ADR 0148), owner only. The form sits on the TeamLogins slice's
/// page, so the answer is a redirect back to it with the outcome.
/// </summary>
[RequireTenant]
[RequirePermission(Permissions.SettingsManage)]
[Route("admin/settings/team")]
public sealed class InviteLoginController(IStaffInvitationService invitations, IUserService users, ILocalizationService localizer) : SalonControllerBase
{
    private const string ListPath = "/admin/settings/team";

    [HttpPost("{id:guid}/invite")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Invite(Guid id, CancellationToken cancellationToken)
    {
        // Another salon's id looks the same as a missing one (tenant filter).
        if (await users.FindByIdAsync(id, cancellationToken) is not { } user)
        {
            return NotFound();
        }

        var outcome = await invitations.SendAsync(id, cancellationToken);
        if (outcome == StaffInvitationOutcome.Sent)
        {
            SetFlash(outcome.Message(localizer, user.DisplayName));
        }
        else
        {
            SetProblem(outcome.Message(localizer, user.DisplayName));
        }

        return Redirect(ListPath);
    }
}