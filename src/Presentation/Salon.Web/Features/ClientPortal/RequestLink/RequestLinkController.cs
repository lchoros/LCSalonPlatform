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
/// an email address takes the text-code sign-in of ADR 0083, which stays as it was. The POST is anti-forgery protected
/// and shares the code request's limit per address (<see cref="PublicBookingDefaults.SmsCodeRateLimitPolicy"/>); the
/// service limits how many links one client is sent in an hour.
/// </summary>
[ClientPortalGate]
public sealed class RequestLinkController(
    IDispatcher dispatcher,
    ILocalizationService localizer,
    ITenantContext tenantContext,
    IClientPortalSession session) : SalonControllerBase
{
    [HttpGet(ClientPortalDefaults.LinkPagePath)]
    public IActionResult Ask()
    {
        // Already in: straight on. The list decides whether the session still stands.
        if (tenantContext.TenantId is { } tenantId && session.Read(Request, tenantId) is not null)
        {
            return LocalRedirect(ClientPortalDefaults.VisitsPath);
        }

        return View(ViewModelFor(null, TakeFlash()));
    }

    [HttpPost(ClientPortalDefaults.LinkPagePath)]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(PublicBookingDefaults.SmsCodeRateLimitPolicy)]
    public async Task<IActionResult> Ask(RequestLinkCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        try
        {
            await dispatcher.SendAsync(command, cancellationToken);
        }
        catch (ValidationException ex)
        {
            ModelState.AddValidationFailures(ex.Errors);
            return View(ViewModelFor(command.EmailOrPhone, null));
        }

        SetFlash(localizer["ClientPortal.Link.Sent"]);
        return LocalRedirect(ClientPortalDefaults.LinkPagePath);
    }

    private static RequestLinkViewModel ViewModelFor(string? typed, string? flash)
        => new(typed, flash, ClientPortalDefaults.LinkPagePath, ClientPortalDefaults.SignInPath, PublicBookingDefaults.BookPath);
}

/// <param name="EmailOrPhone">What was typed, for the form to show again after a refusal.</param>
/// <param name="Flash">The one answer after a request, or "signed out"; null otherwise.</param>
/// <param name="FormPath">Where the form posts.</param>
/// <param name="TextCodePath">The text-code sign-in, for a client with no email address.</param>
public sealed record RequestLinkViewModel(string? EmailOrPhone, string? Flash, string FormPath, string TextCodePath, string BookPath);