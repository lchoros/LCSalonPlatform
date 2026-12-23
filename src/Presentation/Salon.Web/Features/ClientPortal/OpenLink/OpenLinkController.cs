using Microsoft.AspNetCore.Mvc;
using Salon.Core.Cqrs;
using Salon.Core.Tenancy;
using Salon.Services.ClientPortal;
using Salon.Web.Framework.ClientPortal;
using Salon.Web.Framework.Controllers;

namespace Salon.Web.Features.ClientPortal.OpenLink;

/// <summary>
/// <c>/my-bookings/link/{secret}</c> (ADR 0113): a client's personal link. One that opens starts the same session a
/// proven number starts (ADR 0083), for this browser only, and goes on to "My bookings". One that does not (unknown,
/// another salon's, expired, taken back, or its card can no longer sign in) gets one plain page with a way to ask
/// again, and no session; it does not say which. Nothing here is cached, indexed, or sent on as a referrer, so the
/// secret in the address does not travel further than it came.
/// </summary>
[ClientPortalGate]
public sealed class OpenLinkController(IDispatcher dispatcher, ITenantContext tenantContext, IClientPortalSession session) : SalonControllerBase
{
    [HttpGet(ClientPortalDefaults.LinkPagePath + "/{token}")]
    public async Task<IActionResult> Open(string token, [FromQuery(Name = ClientPortalDefaults.ReturnParameter)] string? returnPath, CancellationToken cancellationToken)
    {
        KeepPrivate();
        var clientId = await dispatcher.SendAsync(new OpenLinkCommand(token), cancellationToken);

        // The gate has already turned a request without a salon into a 404.
        if (clientId is not { } client || tenantContext.TenantId is not { } tenantId)
        {
            Response.StatusCode = StatusCodes.Status404NotFound;
            return View("NotValid", new LinkNotValidViewModel(ClientPortalDefaults.LinkPagePath));
        }

        // Not remembered: a link may be opened on a borrowed device, so the session ends as ADR 0083 says.
        session.Start(Response, tenantId, client, remember: false);
        // Asked for from a booking (ADR 0140): back to its step. The address may have been written by anybody, so only a
        // step of this salon's booking is kept.
        return LocalRedirect(ClientPortalDefaults.SafeReturn(returnPath) ?? ClientPortalDefaults.VisitsPath);
    }

    /// <summary>
    /// <c>/m/{secret}</c>: the short address a text carries. It only forwards to the full one, which decides; the
    /// secret is escaped, so the target is always a path on this site.
    /// </summary>
    [HttpGet(ClientPortalDefaults.ShortLinkPrefix + "/{token}")]
    public IActionResult Forward(string token)
    {
        KeepPrivate();
        return LocalRedirect(ClientAccessLinkPaths.LinkPath(token));
    }

    private void KeepPrivate()
    {
        Response.Headers["Referrer-Policy"] = "no-referrer";
        Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
        Response.Headers.CacheControl = "no-store";
    }
}

/// <param name="AskPath">The page that emails a new link.</param>
public sealed record LinkNotValidViewModel(string AskPath);