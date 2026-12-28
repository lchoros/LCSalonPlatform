using FluentValidation;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Salon.Core.Booking;
using Salon.Core.Cqrs;
using Salon.Services.Booking;
using Salon.Services.Localization;
using Salon.Web.Framework.Booking;
using Salon.Web.Framework.Booking.Code;
using Salon.Web.Framework.ClientPortal;
using Salon.Web.Framework.Controllers;
using Salon.Web.Framework.Mvc;

namespace Salon.Web.Features.Booking.ProveOwner;

/// <summary>
/// <c>/book/mine/{token}</c> (ADR 0154): somebody opened the link of a visit without being signed in as its client. The
/// page shows where a code would go, masked, and nothing about the visit; the code goes only when the button is pressed.
/// The right code signs that client in and leads back to the page they came for.
/// </summary>
[ClientPortalGate]
[Route("book/mine/{token}")]
public sealed class ProveOwnerController(IDispatcher dispatcher, ILocalizationService localizer, IVisitOwnerService owners, IClientSignIn signIn) : SalonControllerBase
{
    [HttpGet("")]
    public async Task<IActionResult> Ask(string token, [FromQuery(Name = ClientPortalDefaults.ReturnParameter)] string? returnPath, CancellationToken cancellationToken)
    {
        VisitOwnerOnlyAttribute.KeepPrivate(Response);
        var back = Back(token, returnPath);
        var access = await AccessAsync(token, cancellationToken);
        return access == VisitAccess.Owner ? LocalRedirect(back) : await AskViewAsync(token, back, access, null, cancellationToken);
    }

    [HttpPost("")]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(PublicBookingDefaults.SmsCodeRateLimitPolicy)]
    public async Task<IActionResult> Send(string token, [FromForm(Name = ClientPortalDefaults.ReturnParameter)] string? returnPath, CancellationToken cancellationToken)
    {
        VisitOwnerOnlyAttribute.KeepPrivate(Response);
        var back = Back(token, returnPath);
        string? problemKey = null;
        try
        {
            if (await dispatcher.SendAsync(new SendOwnerCodeCommand(token), cancellationToken) is { } id)
            {
                return LocalRedirect(ClientPortalDefaults.WithReturn($"{PublicBookingDefaults.OwnerPath(token)}/{id}", back));
            }
        }
        catch (PhoneVerificationRateLimitedException limited)
        {
            problemKey = limited.Channel == CodeChannel.Email ? "Booking.Public.Validation.TooManyCodesEmail" : "Booking.Public.Validation.TooManyCodes";
        }
        catch (VerificationCodeNotSentException notSent)
        {
            await CodeNotSentReply.MarkAsync(HttpContext, notSent);
            problemKey = CodeNotSentReply.MessageKey;
        }

        return await AskViewAsync(token, back, await AccessAsync(token, cancellationToken), problemKey, cancellationToken);
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Code(string token, Guid id, [FromQuery(Name = ClientPortalDefaults.ReturnParameter)] string? returnPath, CancellationToken cancellationToken, bool stay = true)
    {
        VisitOwnerOnlyAttribute.KeepPrivate(Response);
        var back = Back(token, returnPath);
        if (await dispatcher.SendAsync(new PendingOwnerQuery(token, id), cancellationToken) is not { } pending)
        {
            return NotFound();
        }

        // Back over a code that was already right.
        return !pending.IsUsable && await AccessAsync(token, cancellationToken) == VisitAccess.Owner
            ? LocalRedirect(back)
            : View(CodeViewModelFor(token, back, pending, pending.IsUsable ? null : "Booking.Public.Verify.Expired", stay));
    }

    /// <summary>"Send again" (ADR 0166): one more code for this visit, and the same page. When there can be none, the first page says why.</summary>
    [HttpPost("{id:guid}/again")]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(PublicBookingDefaults.SmsCodeRateLimitPolicy)]
    public async Task<IActionResult> Again(string token, Guid id, bool staySignedIn, [FromForm(Name = ClientPortalDefaults.ReturnParameter)] string? returnPath, CancellationToken cancellationToken)
    {
        VisitOwnerOnlyAttribute.KeepPrivate(Response);
        var back = Back(token, returnPath);
        CodeAgainOutcome? outcome = null;
        var reply = await this.SendAgainAsync(back, staySignedIn, async () => (outcome = await dispatcher.SendAsync(new SendOwnerCodeAgainCommand(token, id), cancellationToken)).Value);
        return outcome == CodeAgainOutcome.NotPossible ? LocalRedirect(ClientPortalDefaults.WithReturn(PublicBookingDefaults.OwnerPath(token), back)) : reply;
    }

    [HttpPost("{id:guid}")]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(PublicBookingDefaults.CodeVerifyRateLimitPolicy)]
    public async Task<IActionResult> Code(string token, Guid id, string? code, bool staySignedIn, [FromForm(Name = ClientPortalDefaults.ReturnParameter)] string? returnPath, CancellationToken cancellationToken)
    {
        VisitOwnerOnlyAttribute.KeepPrivate(Response);
        var back = Back(token, returnPath);
        if (await dispatcher.SendAsync(new PendingOwnerQuery(token, id), cancellationToken) is not { } pending)
        {
            return NotFound();
        }

        VisitOwnerProof proof;
        try
        {
            proof = await dispatcher.SendAsync(new ProveOwnerCommand(token, id, code), cancellationToken);
        }
        catch (ValidationException ex)
        {
            ModelState.AddValidationFailures(ex.Errors);
            return View(CodeViewModelFor(token, back, pending, null, staySignedIn));
        }

        switch (proof.Outcome)
        {
            case PhoneVerificationOutcome.Verified when proof.ClientId is { } clientId:
                signIn.Start(Response, clientId, staySignedIn);
                return LocalRedirect(back);
            case PhoneVerificationOutcome.AlreadyVerified when await AccessAsync(token, cancellationToken) == VisitAccess.Owner:
                // The button pressed twice.
                return LocalRedirect(back);
            case PhoneVerificationOutcome.WrongCode:
                ModelState.AddModelError(nameof(ProveOwnerCommand.Code), localizer.Plural("Booking.Public.Verify.Wrong", proof.AttemptsLeft));
                return View(CodeViewModelFor(token, back, pending, null, staySignedIn));
            case PhoneVerificationOutcome.TooManyAttempts:
                return View(CodeViewModelFor(token, back, pending, "Booking.Public.Verify.TooMany"));
            case null:
                return NotFound();
            default:
                return View(CodeViewModelFor(token, back, pending, "Booking.Public.Verify.Expired"));
        }
    }

    private Task<VisitAccess> AccessAsync(string token, CancellationToken cancellationToken)
    {
        var session = signIn.Current(Request);
        return owners.CheckAsync(token, session?.ClientId, session?.IssuedAt, cancellationToken);
    }

    /// <summary>The way back is the visitor's to write: only this visit's own two pages are kept.</summary>
    private static string Back(string token, string? returnPath)
    {
        var cancel = PublicBookingDefaults.CancelPath(token);
        var change = PublicBookingDefaults.ChangePath(token);
        return ClientPortalDefaults.SafeReturn(returnPath) is { } safe && (safe == change || safe.StartsWith(change + "?", StringComparison.Ordinal)) ? safe : cancel;
    }

    private async Task<IActionResult> AskViewAsync(string token, string back, VisitAccess access, string? problemKey, CancellationToken cancellationToken)
    {
        var prompt = await dispatcher.SendAsync(new VisitOwnerQuery(token), cancellationToken);
        var refusalKey = prompt.State switch
        {
            VisitOwnerState.Open => null,
            VisitOwnerState.Over => "Booking.Public.Cancel.Already",
            VisitOwnerState.Started => "Booking.Public.Cancel.TooLate",
            VisitOwnerState.NoContact => "Booking.Owner.NoContact",
            _ => "Booking.Public.Cancel.Invalid",
        };
        return View("Ask", new AskOwnerViewModel(
            PublicBookingDefaults.OwnerPath(token),
            back,
            prompt.Channel == CodeChannel.Text ? "Booking.Owner.LeadText" : "Booking.Owner.LeadEmail",
            prompt.MaskedContact,
            refusalKey,
            prompt.State == VisitOwnerState.NoContact ? "owner-no-contact" : "owner-refused",
            access == VisitAccess.OtherClient,
            problemKey));
    }

    private static OwnerCodeViewModel CodeViewModelFor(string token, string back, PendingVisitOwner pending, string? problemKey, bool staySignedIn = true)
        => new(
            pending.Channel == CodeChannel.Text ? "Booking.Public.Verify.Title" : "Booking.Public.Verify.TitleEmail",
            pending.Channel == CodeChannel.Text ? "Booking.Public.Verify.Sent" : "Booking.Public.Verify.SentByEmail",
            pending.MaskedContact,
            back,
            ClientPortalDefaults.WithReturn(PublicBookingDefaults.OwnerPath(token), back),
            problemKey,
            staySignedIn);
}

/// <param name="ReturnPath">The visit's page to go on to.</param>
/// <param name="RefusalKey">Why no code is offered; null when one is.</param>
/// <param name="ProblemKey">Why the last try sent nothing.</param>
public sealed record AskOwnerViewModel(string FormPath, string ReturnPath, string LeadKey, string? MaskedContact, string? RefusalKey, string RefusalTestId, bool IsOtherClient, string? ProblemKey);

/// <param name="AskAgainPath">Where to ask for a new code.</param>
/// <param name="ProblemKey">Why this code can no longer be used; null while it can.</param>
public sealed record OwnerCodeViewModel(string TitleKey, string SentKey, string SentTo, string ReturnPath, string AskAgainPath, string? ProblemKey, bool StaySignedIn);