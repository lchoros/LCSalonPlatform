using Microsoft.AspNetCore.Mvc;
using Salon.Core.Cqrs;
using Salon.Core.Tenancy;
using Salon.Services.ClientPortal;
using Salon.Services.Localization;
using Salon.Web.Framework.Booking;
using Salon.Web.Framework.ClientPortal;
using Salon.Web.Framework.Controllers;

namespace Salon.Web.Features.ClientPortal.SignOut;

/// <summary>
/// <c>POST /my-bookings/sign-out</c> (ADR 0083): the client's cookie goes and the page that emails a personal link
/// says so (ADR 0113); every personal link of the card stops opening. Only the client's
/// own cookies are touched; a member of staff signed in on the same browser stays signed in. Since a sign-in can
/// outlive the browser (ADR 0102), signing out also ends it on every other device, and what this device remembered
/// for the booking form goes with it: "not you?" must leave nothing of the person before.
/// </summary>
[ClientPortalGate]
public sealed class SignOutController(
    IDispatcher dispatcher,
    IClientPortalSession session,
    IReturningClientCookie returning,
    ITenantContext tenantContext,
    ILocalizationService localizer) : SalonControllerBase
{
    [HttpPost(ClientPortalDefaults.SignOutPath)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Leave([FromForm(Name = ClientPortalDefaults.ReturnParameter)] string? returnPath, CancellationToken cancellationToken)
    {
        if (tenantContext.TenantId is { } tenantId && session.Read(Request, tenantId) is { } current)
        {
            await dispatcher.SendAsync(new SignOutEverywhereCommand(current.ClientId), cancellationToken);
        }

        session.Clear(Response);
        returning.Forget(Response);

        // From the booking's last step: back to it, where the empty form says the rest.
        if (ClientPortalDefaults.SafeReturn(returnPath) is { } back)
        {
            return LocalRedirect(back);
        }

        SetFlash(localizer["ClientPortal.SignIn.SignedOut"]);
        return Redirect(ClientPortalDefaults.LinkPagePath);
    }
}

/// <summary>Ends every sign-in of the card, wherever its cookie was copied to (ADR 0102). A command: the cut-off is written.</summary>
/// <param name="ClientId">From the client's own cookie, read and found alive by the controller.</param>
public sealed record SignOutEverywhereCommand(Guid ClientId) : ICommand<bool>;

public sealed class SignOutEverywhereHandler(IClientPortalService portal) : IRequestHandler<SignOutEverywhereCommand, bool>
{
    public async Task<bool> HandleAsync(SignOutEverywhereCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        await portal.SignOutEverywhereAsync(request.ClientId, cancellationToken);
        return true;
    }
}