using FluentValidation;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Salon.Core.Booking;
using Salon.Core.Cqrs;
using Salon.Core.Tenancy;
using Salon.Services.Booking;
using Salon.Services.Localization;
using Salon.Web.Framework.Booking;
using Salon.Web.Framework.Booking.Code;
using Salon.Web.Framework.ClientPortal;
using Salon.Web.Framework.Controllers;
using Salon.Web.Framework.Infrastructure;
using Salon.Web.Framework.Mvc;

namespace Salon.Web.Features.Booking.GetStarted;

/// <summary>
/// "Get started" (ADR 0153), between the chosen time and the details: the email address, then the code sent to it. A
/// client the salon knows by that address is signed in and only confirms; a new one goes on to the form with the address
/// proven, and is not asked for a code again. Every page carries the way back to the step it was opened from.
/// </summary>
[RequireTenant]
[FeatureGate(nameof(FeaturesOptions.GetStarted))]
[ClientPortalGate]
[Route("book/{serviceId:guid}/start")]
public sealed class GetStartedController(
    IDispatcher dispatcher,
    ILocalizationService localizer,
    ITenantContext tenantContext,
    IReturningClientCookie returning,
    IProvenEmailCookie proven,
    IClientSignIn signIn) : SalonControllerBase
{
    /// <param name="change">The client wants to use another address than the one just proven.</param>
    [HttpGet("")]
    public IActionResult Start(Guid serviceId, [FromQuery(Name = ClientPortalDefaults.ReturnParameter)] string? returnPath, bool change)
    {
        Response.Headers.CacheControl = "no-store";
        var back = Back(serviceId, returnPath);
        if (change)
        {
            proven.Forget(Response);
        }
        else if (IsDone())
        {
            return LocalRedirect(back);
        }

        var email = change ? null : returning.Read(Request, tenantContext.TenantId!.Value)?.Email;
        return View(ViewModelFor(serviceId, back, email));
    }

    [HttpPost("")]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(PublicBookingDefaults.SmsCodeRateLimitPolicy)]
    public async Task<IActionResult> Start(Guid serviceId, string? email, [FromForm(Name = ClientPortalDefaults.ReturnParameter)] string? returnPath, CancellationToken cancellationToken)
    {
        var back = Back(serviceId, returnPath);
        try
        {
            return await dispatcher.SendAsync(new AskEmailCommand(serviceId, email), cancellationToken) is { } id
                ? LocalRedirect(ClientPortalDefaults.WithReturn($"/book/{serviceId}/start/{id}", back))
                : NotFound();
        }
        catch (ValidationException ex)
        {
            ModelState.AddValidationFailures(ex.Errors);
        }
        catch (PhoneVerificationRateLimitedException)
        {
            ModelState.AddModelError(nameof(AskEmailCommand.Email), localizer["Booking.Public.Validation.TooManyCodesEmail"]);
        }
        catch (VerificationCodeNotSentException notSent)
        {
            await CodeNotSentReply.MarkAsync(HttpContext, notSent);
            ModelState.AddModelError(nameof(AskEmailCommand.Email), localizer[CodeNotSentReply.MessageKey]);
        }

        return View(ViewModelFor(serviceId, back, email));
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Code(Guid serviceId, Guid id, [FromQuery(Name = ClientPortalDefaults.ReturnParameter)] string? returnPath, CancellationToken cancellationToken, bool stay = true)
    {
        Response.Headers.CacheControl = "no-store";
        var back = Back(serviceId, returnPath);
        if (await dispatcher.SendAsync(new PendingEmailQuery(id), cancellationToken) is not { } pending)
        {
            return NotFound();
        }

        // Back over a code that was already right.
        return !pending.IsUsable && IsDone()
            ? LocalRedirect(back)
            : View(ViewModelFor(serviceId, back, pending, pending.IsUsable ? null : "Booking.Public.Verify.Expired", stay));
    }

    /// <summary>"Send again" (ADR 0166): one more code to the same address, and the same page.</summary>
    [HttpPost("{id:guid}/again")]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(PublicBookingDefaults.SmsCodeRateLimitPolicy)]
    public async Task<IActionResult> Again(Guid serviceId, Guid id, bool staySignedIn, [FromForm(Name = ClientPortalDefaults.ReturnParameter)] string? returnPath, CancellationToken cancellationToken)
        => await dispatcher.SendAsync(new PendingEmailQuery(id), cancellationToken) is null
            ? NotFound()
            : await this.SendAgainAsync(Back(serviceId, returnPath), staySignedIn, () => dispatcher.SendAsync(new SendCodeAgainCommand(id, PhoneVerificationPurpose.BookingEmail), cancellationToken));

    [HttpPost("{id:guid}")]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(PublicBookingDefaults.CodeVerifyRateLimitPolicy)]
    public async Task<IActionResult> Code(Guid serviceId, Guid id, string? code, bool staySignedIn, [FromForm(Name = ClientPortalDefaults.ReturnParameter)] string? returnPath, CancellationToken cancellationToken)
    {
        var back = Back(serviceId, returnPath);
        if (await dispatcher.SendAsync(new PendingEmailQuery(id), cancellationToken) is not { } pending)
        {
            return NotFound();
        }

        EmailProof proof;
        try
        {
            proof = await dispatcher.SendAsync(new ProveEmailCommand(id, code), cancellationToken);
        }
        catch (ValidationException ex)
        {
            ModelState.AddValidationFailures(ex.Errors);
            return View(ViewModelFor(serviceId, back, pending, null, staySignedIn));
        }

        switch (proof.Outcome)
        {
            case PhoneVerificationOutcome.Verified when proof.ClientId is { } clientId:
                proven.Forget(Response);
                signIn.Start(Response, clientId, staySignedIn);
                return LocalRedirect(back);
            case PhoneVerificationOutcome.Verified:
                proven.Write(Response, tenantContext.TenantId!.Value, new ProvenEmail(proof.Email!, staySignedIn));
                return LocalRedirect(back);
            case PhoneVerificationOutcome.AlreadyVerified when IsDone():
                // The button pressed twice.
                return LocalRedirect(back);
            case PhoneVerificationOutcome.WrongCode:
                ModelState.AddModelError(nameof(ProveEmailCommand.Code), localizer.Plural("Booking.Public.Verify.Wrong", proof.AttemptsLeft));
                return View(ViewModelFor(serviceId, back, pending, null, staySignedIn));
            case PhoneVerificationOutcome.TooManyAttempts:
                return View(ViewModelFor(serviceId, back, pending, "Booking.Public.Verify.TooMany"));
            case null:
                return NotFound();
            default:
                return View(ViewModelFor(serviceId, back, pending, "Booking.Public.Verify.Expired"));
        }
    }

    /// <summary>Nothing left to ask here: signed in, or the address proven a moment ago.</summary>
    private bool IsDone() => signIn.Current(Request) is not null || proven.Read(Request, tenantContext.TenantId!.Value) is not null;

    /// <summary>The step the client came from, when it is one of this service's; else its times.</summary>
    private static string Back(Guid serviceId, string? returnPath)
        => ClientPortalDefaults.SafeReturn(returnPath) is { } safe && safe.StartsWith($"/book/{serviceId}/details?", StringComparison.OrdinalIgnoreCase) ? safe : $"/book/{serviceId}";

    private GetStartedViewModel ViewModelFor(Guid serviceId, string back, string? email)
        => new(serviceId, back, email, signIn.ByPassword ? signIn.PathFrom(back) : null);

    private static GetStartedCodeViewModel ViewModelFor(Guid serviceId, string back, PendingEmailProof pending, string? problemKey, bool staySignedIn = true)
        => new(pending.MaskedEmail, back, ClientPortalDefaults.WithReturn($"/book/{serviceId}/start", back) + "&change=true", problemKey, staySignedIn);
}

/// <param name="ReturnPath">The step to go on with.</param>
/// <param name="Email">What was typed, or what this device remembers from last time.</param>
/// <param name="PasswordPath">Where a client with a password signs in instead (ADR 0159); null while passwords are off.</param>
public sealed record GetStartedViewModel(Guid ServiceId, string ReturnPath, string? Email, string? PasswordPath);

/// <param name="AnotherEmailPath">Where to type the address again, or to ask for a new code.</param>
/// <param name="ProblemKey">Why this code can no longer be used; null while it can.</param>
public sealed record GetStartedCodeViewModel(string MaskedEmail, string ReturnPath, string AnotherEmailPath, string? ProblemKey, bool StaySignedIn);