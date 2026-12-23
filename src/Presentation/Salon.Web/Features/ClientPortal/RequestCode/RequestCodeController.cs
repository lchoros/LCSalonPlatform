using FluentValidation;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Salon.Core.Cqrs;
using Salon.Core.Tenancy;
using Salon.Services.Booking;
using Salon.Services.Localization;
using Salon.Web.Framework.Booking;
using Salon.Web.Framework.ClientPortal;
using Salon.Web.Framework.Controllers;
using Salon.Web.Framework.Mvc;

namespace Salon.Web.Features.ClientPortal.RequestCode;

/// <summary>
/// <c>/my-bookings/sign-in</c> (ADR 0083): the client types the mobile number they book with. A number that can be
/// read always leads to the code page, known to the salon or not, so the page tells nobody who is a client here. The
/// POST is anti-forgery protected and shares the booking flow's limits: so many posts per address
/// (<see cref="PublicBookingDefaults.SmsCodeRateLimitPolicy"/>) and so many codes per number an hour. A client who
/// came from the booking's last step (ADR 0102) is handed back to it afterwards: the way back travels in the address
/// and is only ever an address inside this salon's booking flow.
/// </summary>
[ClientPortalGate]
[TextSignInGate]
public sealed class RequestCodeController(
    IDispatcher dispatcher,
    ILocalizationService localizer,
    ITenantContext tenantContext,
    IClientPortalSession session) : SalonControllerBase
{
    [HttpGet(ClientPortalDefaults.SignInPath)]
    public IActionResult SignIn([FromQuery(Name = ClientPortalDefaults.ReturnParameter)] string? returnPath)
    {
        var back = ClientPortalDefaults.SafeReturn(returnPath);

        // Already in: straight on. The page that is reached decides whether the session still stands.
        if (tenantContext.TenantId is { } tenantId && session.Read(Request, tenantId) is not null)
        {
            return LocalRedirect(back ?? ClientPortalDefaults.VisitsPath);
        }

        return View(new RequestCodeViewModel(null, TakeFlash(), PublicBookingDefaults.BookPath, back));
    }

    [HttpPost(ClientPortalDefaults.SignInPath)]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(PublicBookingDefaults.SmsCodeRateLimitPolicy)]
    public async Task<IActionResult> SignIn(RequestCodeCommand command, [FromForm(Name = ClientPortalDefaults.ReturnParameter)] string? returnPath, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var back = ClientPortalDefaults.SafeReturn(returnPath);

        try
        {
            var verificationId = await dispatcher.SendAsync(command, cancellationToken);
            return LocalRedirect(ClientPortalDefaults.WithReturn(ClientPortalDefaults.CodePath(verificationId), back));
        }
        catch (ValidationException ex)
        {
            ModelState.AddValidationFailures(ex.Errors);
        }
        catch (PhoneVerificationRateLimitedException)
        {
            ModelState.AddModelError(nameof(RequestCodeCommand.Phone), localizer["Booking.Public.Validation.TooManyCodes"]);
        }
        catch (VerificationCodeNotSentException notSent)
        {
            // The provider failed for a moment (ADR 0120): the number stays in the field and the button works again.
            await CodeNotSentReply.MarkAsync(HttpContext, notSent);
            ModelState.AddModelError(string.Empty, localizer[CodeNotSentReply.MessageKey]);
        }

        return View(new RequestCodeViewModel(command.Phone, null, PublicBookingDefaults.BookPath, back));
    }
}

/// <param name="Phone">What was typed, for the form to show again.</param>
/// <param name="Flash">A one-line confirmation left by the previous request (signed out), or null.</param>
/// <param name="ReturnPath">The booking step the client came from and goes back to (ADR 0102); null for a plain sign-in.</param>
/// <param name="LinkPagePath">The page that emails the personal link instead (ADR 0113).</param>
public sealed record RequestCodeViewModel(string? Phone, string? Flash, string BookPath, string? ReturnPath = null, string LinkPagePath = ClientPortalDefaults.LinkPagePath);