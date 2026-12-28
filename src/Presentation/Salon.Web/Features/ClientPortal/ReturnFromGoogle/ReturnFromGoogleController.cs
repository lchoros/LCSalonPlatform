using Microsoft.AspNetCore.Http.Extensions;
using Microsoft.AspNetCore.Mvc;
using Salon.Services.Notifications;
using Salon.Services.Tenancy;
using Salon.Web.Framework.ClientPortal;
using Salon.Web.Framework.Controllers;

namespace Salon.Web.Features.ClientPortal.ReturnFromGoogle;

/// <summary>
/// <c>/signin/google</c> on the platform's host (ADR 0163): the one address Google sends every client back to, because it
/// takes no address per salon. It signs nobody in and reads no code. It sends the browser on to the salon named in our
/// own sealed state, at the address we know for that salon, so nothing in the request can choose another place.
/// </summary>
[ClientGoogleGate(OnPlatform = true)]
public sealed class ReturnFromGoogleController(IGoogleSignInTickets tickets, ITenantLookup tenants, IPublicUrlBuilder urls) : SalonControllerBase
{
    private const string DeniedAtGoogle = "access_denied";

    [HttpGet(ClientPortalDefaults.GoogleCallbackPath)]
    public async Task<IActionResult> Forward(string? state, string? code, string? error, CancellationToken cancellationToken)
    {
        VisitOwnerOnlyAttribute.KeepPrivate(Response);
        // A state that is too old still says which salon: its page has the sentence for that.
        if (tickets.Read(state) is not { } known || await tenants.FindByIdAsync(known.TenantId, cancellationToken) is not { IsActive: true } tenant)
        {
            return NotFound();
        }

        var query = new QueryBuilder { { "state", state! } };
        if (error is not null)
        {
            query.Add("error", error == DeniedAtGoogle ? ClientPortalDefaults.GoogleCancelled : "failed");
        }
        else if (code is not null)
        {
            query.Add("code", code);
        }

        return Redirect(urls.SalonUrl(tenant.Slug, ClientPortalDefaults.GoogleDonePath + query));
    }
}