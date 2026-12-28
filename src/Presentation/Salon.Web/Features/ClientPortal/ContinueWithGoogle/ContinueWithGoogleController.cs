using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Salon.Core.Cqrs;
using Salon.Core.Tenancy;
using Salon.Services.ClientPortal;
using Salon.Services.Localization;
using Salon.Web.Framework.ClientPortal;
using Salon.Web.Framework.Controllers;
using Salon.Web.Framework.Identity;

namespace Salon.Web.Features.ClientPortal.ContinueWithGoogle;

/// <summary>
/// "Continue with Google" on the salon's own host (ADR 0163): the button, and the page the client comes back to. Google
/// itself only knows the platform's address, which sends the browser on to <see cref="Finish"/>. The code is looked at
/// only in the browser that pressed the button here, and whatever goes wrong is a sentence on the sign-in page.
/// </summary>
[ClientGoogleGate]
public sealed class ContinueWithGoogleController(
    IDispatcher dispatcher,
    ILocalizationService localizer,
    ITenantContext tenantContext,
    IGoogleIdentity google,
    IGoogleSignInTickets tickets,
    IClientAccountProofCookie proofs,
    IClientSignIn signIn,
    ILogger<ContinueWithGoogleController> logger) : SalonControllerBase
{
    [HttpPost(ClientPortalDefaults.GooglePath)]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(SalonAuthenticationDefaults.LoginRateLimitPolicy)]
    public IActionResult Start(bool staySignedIn, [FromForm(Name = ClientPortalDefaults.ReturnParameter)] string? returnPath)
    {
        Response.Headers.CacheControl = "no-store";
        return Redirect(google.AuthorizeUrl(tickets.Begin(Response, tenantContext.TenantId!.Value, returnPath, staySignedIn)).AbsoluteUri);
    }

    [HttpGet(ClientPortalDefaults.GoogleDonePath)]
    [EnableRateLimiting(SalonAuthenticationDefaults.LoginRateLimitPolicy)]
    public async Task<IActionResult> Finish(string? state, string? code, string? error, CancellationToken cancellationToken)
    {
        // The code is in the address: it is not kept by the browser and goes to no other site.
        VisitOwnerOnlyAttribute.KeepPrivate(Response);
        var tenantId = tenantContext.TenantId!.Value;
        var known = tickets.Read(state);
        var back = known?.ReturnPath;
        if (tickets.Take(Request, Response, tenantId, known) is not { } trip)
        {
            // The page opened again after the sign-in went well: there is nothing to say.
            return signIn.Current(Request) is not null ? LocalRedirect(back ?? ClientPortalDefaults.VisitsPath) : Refuse("ClientPortal.Google.Expired", back);
        }

        if (error == ClientPortalDefaults.GoogleCancelled)
        {
            return Refuse("ClientPortal.Google.Cancelled", back);
        }

        if (string.IsNullOrEmpty(code) || await google.ExchangeAsync(code, trip.CodeVerifier, trip.Nonce, cancellationToken) is not { } account)
        {
            return Refuse("ClientPortal.Google.Unavailable", back);
        }

        if (!account.IsProven)
        {
            TempData[ClientPortalDefaults.AccountEmailTempDataKey] = account.Email;
            SetFlash(localizer["ClientPortal.Google.CheckAddress"]);
            return LocalRedirect(ClientPortalDefaults.WithReturn(ClientPortalDefaults.AccountPath, back));
        }

        var accepted = await dispatcher.SendAsync(new ContinueWithGoogleCommand(account), cancellationToken);
        if (accepted.ClientId is { } clientId)
        {
            signIn.Start(Response, clientId, trip.StaySignedIn);
            logger.LogInformation("Client {ClientId} signed in with Google", clientId);
            return LocalRedirect(back ?? ClientPortalDefaults.VisitsPath);
        }

        proofs.Write(Response, tenantId, new ClientAccountProof(accepted.ProofId!.Value, WithoutPassword: true));
        return LocalRedirect(ClientPortalDefaults.WithReturn(ClientPortalDefaults.ChoosePasswordPath, back));
    }

    private LocalRedirectResult Refuse(string reasonKey, string? back)
    {
        SetProblem(localizer[reasonKey]);
        return LocalRedirect(ClientPortalDefaults.WithReturn(ClientPortalDefaults.PasswordPath, back));
    }
}