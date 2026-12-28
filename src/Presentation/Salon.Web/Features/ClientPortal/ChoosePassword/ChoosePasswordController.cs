using FluentValidation;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Salon.Core.Booking;
using Salon.Core.Cqrs;
using Salon.Core.Tenancy;
using Salon.Services.Booking;
using Salon.Services.ClientPortal;
using Salon.Services.Localization;
using Salon.Web.Framework.Booking;
using Salon.Web.Framework.Booking.Code;
using Salon.Web.Framework.ClientPortal;
using Salon.Web.Framework.Controllers;
using Salon.Web.Framework.Mvc;

namespace Salon.Web.Features.ClientPortal.ChoosePassword;

/// <summary>
/// The last page of "Create account" and "Forgot password?" (ADR 0159): the password, and for somebody new the name and
/// number. It opens only in the browser that entered the code. A number on another card is texted a code first; after
/// it the password is typed once more, because it was not kept anywhere meanwhile. Somebody who came from Google
/// (ADR 0163) gets the same page without the password.
/// </summary>
[ClientPasswordGate]
public sealed class ChoosePasswordController(
    IDispatcher dispatcher,
    ILocalizationService localizer,
    ITenantContext tenantContext,
    IClientAccountProofCookie proofs,
    IClientSignIn signIn) : SalonControllerBase
{
    [HttpGet(ClientPortalDefaults.ChoosePasswordPath)]
    public async Task<IActionResult> Choose([FromQuery(Name = ClientPortalDefaults.ReturnParameter)] string? returnPath, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        return Proof is { } proof && await dispatcher.SendAsync(new PasswordFormQuery(proof), cancellationToken) is { } asked
            ? View(new ChoosePasswordViewModel(asked, new ChoosePasswordForm(asked.FirstName, asked.LastName, StaySignedIn: true), ClientPortalDefaults.SafeReturn(returnPath), proof.TextCodeId is not null, proof.WithoutPassword))
            : StartAgain(returnPath);
    }

    [HttpPost(ClientPortalDefaults.ChoosePasswordPath)]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(PublicBookingDefaults.AccountFormRateLimitPolicy)]
    public async Task<IActionResult> Choose(ChoosePasswordForm form, [FromForm(Name = ClientPortalDefaults.ReturnParameter)] string? returnPath, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(form);
        Response.Headers.CacheControl = "no-store";
        if (Proof is not { } proof || await dispatcher.SendAsync(new PasswordFormQuery(proof), cancellationToken) is not { } asked)
        {
            return StartAgain(returnPath);
        }

        try
        {
            var result = await dispatcher.SendAsync(new ChoosePasswordCommand(proof, form.Password, form.FirstName, form.LastName, form.Phone), cancellationToken);
            switch (result.Outcome)
            {
                case ClientPasswordOutcome.Saved:
                    proofs.Forget(Response);
                    signIn.Start(Response, result.ClientId!.Value, form.StaySignedIn);
                    if (ClientPortalDefaults.SafeReturn(returnPath) is { } back)
                    {
                        return LocalRedirect(back);
                    }

                    SetFlash(localizer[proof.WithoutPassword ? "ClientPortal.Google.Ready" : "ClientPortal.Account.Saved"]);
                    return LocalRedirect(ClientPortalDefaults.VisitsPath);
                case ClientPasswordOutcome.TextCodeSent:
                    return LocalRedirect(ClientPortalDefaults.WithReturn($"{ClientPortalDefaults.AccountPhonePath}/{result.TextCodeId}", returnPath));
                case ClientPasswordOutcome.ProofGone:
                    return StartAgain(returnPath);
                default:
                    ModelState.AddModelError(string.Empty, localizer["ClientPortal.Account.DifferentCards"]);
                    break;
            }
        }
        catch (ValidationException ex)
        {
            ModelState.AddValidationFailures(ex.Errors);
        }
        catch (PhoneVerificationRateLimitedException)
        {
            ModelState.AddModelError(nameof(form.Phone), localizer["Booking.Public.Validation.TooManyCodes"]);
        }
        catch (VerificationCodeNotSentException notSent)
        {
            await CodeNotSentReply.MarkAsync(HttpContext, notSent);
            ModelState.AddModelError(nameof(form.Phone), localizer[CodeNotSentReply.MessageKey]);
        }

        return View(new ChoosePasswordViewModel(asked, form with { Password = null }, ClientPortalDefaults.SafeReturn(returnPath), false, proof.WithoutPassword));
    }

    [HttpGet(ClientPortalDefaults.AccountPhonePath + "/{id:guid}")]
    public async Task<IActionResult> Code(Guid id, [FromQuery(Name = ClientPortalDefaults.ReturnParameter)] string? returnPath, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        if (Proof is null)
        {
            return StartAgain(returnPath);
        }

        return await dispatcher.SendAsync(new PendingAccountPhoneQuery(id), cancellationToken) is { } pending
            ? View(CodeViewModelFor(returnPath, pending, pending.IsUsable ? null : "Booking.Public.Verify.Expired"))
            : NotFound();
    }

    [HttpPost(ClientPortalDefaults.AccountPhonePath + "/{id:guid}")]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(PublicBookingDefaults.CodeVerifyRateLimitPolicy)]
    public async Task<IActionResult> Code(Guid id, string? code, [FromForm(Name = ClientPortalDefaults.ReturnParameter)] string? returnPath, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        if (Proof is not { } proof)
        {
            return StartAgain(returnPath);
        }

        if (await dispatcher.SendAsync(new PendingAccountPhoneQuery(id), cancellationToken) is not { } pending)
        {
            return NotFound();
        }

        AccountCodeCheck check;
        try
        {
            check = await dispatcher.SendAsync(new ProveAccountPhoneCommand(id, code), cancellationToken);
        }
        catch (ValidationException ex)
        {
            ModelState.AddValidationFailures(ex.Errors);
            return View(CodeViewModelFor(returnPath, pending, null));
        }

        switch (check.Outcome)
        {
            case PhoneVerificationOutcome.Verified:
                proofs.Write(Response, tenantContext.TenantId!.Value, proof with { TextCodeId = id });
                return LocalRedirect(ClientPortalDefaults.WithReturn(ClientPortalDefaults.ChoosePasswordPath, returnPath));
            case PhoneVerificationOutcome.AlreadyVerified when proof.TextCodeId == id:
                // The button pressed twice.
                return LocalRedirect(ClientPortalDefaults.WithReturn(ClientPortalDefaults.ChoosePasswordPath, returnPath));
            case PhoneVerificationOutcome.WrongCode:
                ModelState.AddModelError(nameof(ProveAccountPhoneCommand.Code), localizer.Plural("Booking.Public.Verify.Wrong", check.AttemptsLeft));
                return View(CodeViewModelFor(returnPath, pending, null));
            case PhoneVerificationOutcome.TooManyAttempts:
                return View(CodeViewModelFor(returnPath, pending, "Booking.Public.Verify.TooMany"));
            case null:
                return NotFound();
            default:
                return View(CodeViewModelFor(returnPath, pending, "Booking.Public.Verify.Expired"));
        }
    }

    /// <summary>"Send again" (ADR 0166): one more text, only in the browser that proved the address, and the same page.</summary>
    [HttpPost(ClientPortalDefaults.AccountPhonePath + "/{id:guid}/again")]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(PublicBookingDefaults.SmsCodeRateLimitPolicy)]
    public async Task<IActionResult> Again(Guid id, [FromForm(Name = ClientPortalDefaults.ReturnParameter)] string? returnPath, CancellationToken cancellationToken)
    {
        if (Proof is null)
        {
            return StartAgain(returnPath);
        }

        return await dispatcher.SendAsync(new PendingAccountPhoneQuery(id), cancellationToken) is null
            ? NotFound()
            : await this.SendAgainAsync(returnPath, true, () => dispatcher.SendAsync(new SendCodeAgainCommand(id, PhoneVerificationPurpose.ClientAccount), cancellationToken));
    }

    private ClientAccountProof? Proof => proofs.Read(Request, tenantContext.TenantId!.Value);

    /// <summary>No code was entered in this browser, or it is spent or too old: the address is asked for again.</summary>
    private LocalRedirectResult StartAgain(string? returnPath)
    {
        proofs.Forget(Response);
        SetFlash(localizer["ClientPortal.Account.ProofGone"]);
        return LocalRedirect(ClientPortalDefaults.WithReturn(ClientPortalDefaults.AccountPath, returnPath));
    }

    private static AccountPhoneCodeViewModel CodeViewModelFor(string? returnPath, PendingAccountCode pending, string? problemKey)
        => new(pending.MaskedContact, ClientPortalDefaults.SafeReturn(returnPath), ClientPortalDefaults.WithReturn(ClientPortalDefaults.ChoosePasswordPath, returnPath), problemKey);
}

/// <summary>The form as posted and as shown again. The password is blanked before it goes back to the view.</summary>
public sealed record ChoosePasswordForm(string? FirstName = null, string? LastName = null, string? Phone = null, string? Password = null, bool StaySignedIn = false)
{
    /// <summary>Keeps the password and the person out of any log line that prints the form.</summary>
    public override string ToString() => nameof(ChoosePasswordForm);
}

/// <param name="Asked">What this person is asked for.</param>
/// <param name="NumberProven">The texted code was right a moment ago; the password is typed once more.</param>
/// <param name="WithoutPassword">Google proved the address: only what the salon needs is asked.</param>
public sealed record ChoosePasswordViewModel(ClientPasswordForm Asked, ChoosePasswordForm Form, string? ReturnPath, bool NumberProven, bool WithoutPassword)
{
    public string TitleKey => WithoutPassword ? "ClientPortal.Google.FinishTitle" : "ClientPortal.Account.PasswordTitle";

    public string NewLeadKey => WithoutPassword ? "ClientPortal.Google.NewLead" : "ClientPortal.Account.NewLead";

    public string NumberProvenKey => WithoutPassword ? "ClientPortal.Google.NumberProven" : "ClientPortal.Account.NumberProven";

    public string StayHintKey => WithoutPassword ? "ClientPortal.Google.StayHint" : "ClientPortal.Password.StayHint";

    public string SubmitKey => WithoutPassword ? "ClientPortal.Google.Finish" : "ClientPortal.Account.Submit";
}

/// <param name="AnotherPhonePath">Where to type another number, or to ask for a new code.</param>
/// <param name="ProblemKey">Why this code can no longer be used; null while it can.</param>
public sealed record AccountPhoneCodeViewModel(string MaskedPhone, string? ReturnPath, string AnotherPhonePath, string? ProblemKey);