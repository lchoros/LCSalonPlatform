using FluentValidation;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Salon.Core.Cqrs;
using Salon.Services.Localization;
using Salon.Web.Framework.ClientPortal;
using Salon.Web.Framework.Controllers;
using Salon.Web.Framework.Identity;
using Salon.Web.Framework.Mvc;

namespace Salon.Web.Features.ClientPortal.PasswordSignIn;

/// <summary>
/// <c>/my-bookings/password</c> (ADR 0159): a client signs in with an email address and a password, and goes on to "My
/// bookings" or back to the step of the booking they came from. One sentence answers a wrong address, a wrong password
/// and too many tries, so the page never tells who is a client here. The POST shares the limit per address of the staff
/// login.
/// </summary>
[ClientPasswordGate]
public sealed class PasswordSignInController(IDispatcher dispatcher, ILocalizationService localizer, IClientSignIn signIn) : SalonControllerBase
{
    [HttpGet(ClientPortalDefaults.PasswordPath)]
    public IActionResult SignIn([FromQuery(Name = ClientPortalDefaults.ReturnParameter)] string? returnPath)
    {
        Response.Headers.CacheControl = "no-store";
        var back = ClientPortalDefaults.SafeReturn(returnPath);

        // Already in: straight on. The list, or the step, decides whether the session still stands.
        return signIn.Current(Request) is not null
            ? LocalRedirect(back ?? ClientPortalDefaults.VisitsPath)
            : View(ViewModelFor(null, true, back, TakeFlash(), TakeProblem()));
    }

    [HttpPost(ClientPortalDefaults.PasswordPath)]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(SalonAuthenticationDefaults.LoginRateLimitPolicy)]
    public async Task<IActionResult> SignIn(string? email, string? password, bool staySignedIn, [FromForm(Name = ClientPortalDefaults.ReturnParameter)] string? returnPath, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        var back = ClientPortalDefaults.SafeReturn(returnPath);
        try
        {
            var attempt = await dispatcher.SendAsync(new PasswordSignInCommand(email, password), cancellationToken);
            if (attempt.NeedsPhone)
            {
                // The salon took the number off the card: it is asked for on the pages that prove the address (ADR 0102).
                SetFlash(localizer["ClientPortal.Password.NeedsPhone"]);
                return LocalRedirect(ClientPortalDefaults.WithReturn(ClientPortalDefaults.AccountPath, back));
            }

            if (attempt.ClientId is { } clientId)
            {
                signIn.Start(Response, clientId, staySignedIn);
                return LocalRedirect(back ?? ClientPortalDefaults.VisitsPath);
            }

            ModelState.AddModelError(string.Empty, localizer["ClientPortal.Password.Wrong"]);
        }
        catch (ValidationException ex)
        {
            ModelState.AddValidationFailures(ex.Errors);
        }

        return View(ViewModelFor(email, staySignedIn, back));
    }

    private PasswordSignInViewModel ViewModelFor(string? email, bool staySignedIn, string? back, string? flash = null, string? problem = null) => new(
        email,
        staySignedIn,
        back,
        flash,
        problem,
        signIn.ByGoogle,
        ClientPortalDefaults.WithReturn(ClientPortalDefaults.AccountPath, back),
        ClientPortalDefaults.WithReturn(ClientPortalDefaults.ForgotPasswordPath, back),
        ClientPortalDefaults.WithReturn(ClientPortalDefaults.LinkPagePath, back));
}

/// <param name="Flash">"You have signed out"; null otherwise.</param>
/// <param name="Problem">Why signing in with Google led back here (ADR 0163); null otherwise.</param>
/// <param name="ReturnPath">The step of a booking this was opened from; null otherwise.</param>
/// <param name="LinkPath">The emailed link (ADR 0113), for somebody without a password.</param>
public sealed record PasswordSignInViewModel(string? Email, bool StaySignedIn, string? ReturnPath, string? Flash, string? Problem, bool ByGoogle, string CreatePath, string ForgotPath, string LinkPath);