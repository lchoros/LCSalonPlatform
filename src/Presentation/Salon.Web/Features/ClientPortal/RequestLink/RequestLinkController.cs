using FluentValidation;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Salon.Core.Cqrs;
using Salon.Core.Tenancy;
using Salon.Services.Localization;
using Salon.Web.Framework.Booking;
using Salon.Web.Framework.ClientPortal;
using Salon.Web.Framework.Controllers;
using Salon.Web.Framework.Mvc;

namespace Salon.Web.Features.ClientPortal.RequestLink;

/// <summary>
/// <c>/my-bookings/link</c> (ADR 0113): where "My bookings" sends a visitor without a session. The client types the
/// email address or mobile number they book with and is always told the same sentence, "if we know you, we have sent
/// your link", whether or not anybody matched; the link goes by email only to a client of this salon. A client without
/// an email address takes the text-code sign-in of ADR 0083 while that is open (off by default, ADR 0140). Asked for from
/// a booking, the page keeps the way back to its step and the link leads there (ADR 0140). The POST is anti-forgery protected
/// and shares the code request's limit per address (<see cref="PublicBookingDefaults.SmsCodeRateLimitPolicy"/>); the
/// service limits how many links one client is sent in an hour.
/// </summary>
[ClientPortalGate]
public sealed class RequestLinkController(
    IDispatcher dispatcher,
    ILocalizationService localizer,
    ITenantContext tenantContext,
    IClientPortalSession session,
    IClientSignIn signIn) : SalonControllerBase
{
    [HttpGet(ClientPortalDefaults.LinkPagePath)]
    public IActionResult Ask([FromQuery(Name = ClientPortalDefaults.ReturnParameter)] string? returnPath)
    {
        // The address is the visitor's to write: only a step of this salon's booking is kept.
        var back = ClientPortalDefaults.SafeReturn(returnPath);

        // Already in: straight on. The list, or the step, decides whether the session still stands.
        if (tenantContext.TenantId is { } tenantId && session.Read(Request, tenantId) is not null)
        {
            return LocalRedirect(back ?? ClientPortalDefaults.VisitsPath);
        }

        return View(ViewModelFor(null, TakeFlash(), back));
    }

    [HttpPost(ClientPortalDefaults.LinkPagePath)]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(PublicBookingDefaults.SmsCodeRateLimitPolicy)]
    public async Task<IActionResult> Ask(RequestLinkCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var back = ClientPortalDefaults.SafeReturn(command.ReturnPath);
        try
        {
            await dispatcher.SendAsync(command with { ReturnPath = back }, cancellationToken);
        }
        catch (ValidationException ex)
        {
            ModelState.AddValidationFailures(ex.Errors);
            return View(ViewModelFor(command.EmailOrPhone, null, back));
        }

        SetFlash(localizer["ClientPortal.Link.Sent"]);
        return LocalRedirect(ClientPortalDefaults.WithReturn(ClientPortalDefaults.LinkPagePath, back));
    }

    private RequestLinkViewModel ViewModelFor(string? typed, string? flash, string? back)
        => new(typed, flash, ClientPortalDefaults.LinkPagePath, signIn.ByText ? ClientPortalDefaults.WithReturn(ClientPortalDefaults.SignInPath, back) : null, PublicBookingDefaults.BookPath, back);
}

/// <param name="EmailOrPhone">What was typed, for the form to show again after a refusal.</param>
/// <param name="Flash">The one answer after a request, or "signed out"; null otherwise.</param>
/// <param name="FormPath">Where the form posts.</param>
/// <param name="TextCodePath">The text-code sign-in, for a client with no email address; null while it is closed (ADR 0140).</param>
/// <param name="ReturnPath">The step of a booking this was asked from (ADR 0140); the form sends it on and the page links back to it.</param>
public sealed record RequestLinkViewModel(string? EmailOrPhone, string? Flash, string FormPath, string? TextCodePath, string BookPath, string? ReturnPath = null);