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

namespace Salon.Web.Features.ClientPortal.ProveAccountEmail;

/// <summary>
/// "Create account" and "Forgot password?" (ADR 0159) under two addresses, one use case: the email address, then the code
/// sent to it. Both answer the same for an address the salon knows and one it does not. The right code opens the page
/// that takes the password, in this browser only.
/// </summary>
[ClientPasswordGate]
public sealed class ProveAccountEmailController(
    IDispatcher dispatcher,
    ILocalizationService localizer,
    ITenantContext tenantContext,
    IClientAccountProofCookie proofs,
    IClientSignIn signIn) : SalonControllerBase
{
    [HttpGet(ClientPortalDefaults.AccountPath)]
    [HttpGet(ClientPortalDefaults.ForgotPasswordPath)]
    public IActionResult Email([FromQuery(Name = ClientPortalDefaults.ReturnParameter)] string? returnPath)
    {
        Response.Headers.CacheControl = "no-store";
        // Google named an address it does not answer for (ADR 0163): the code goes to it without typing it again.
        return View(ViewModelFor(TempData[ClientPortalDefaults.AccountEmailTempDataKey] as string, returnPath, TakeFlash()));
    }

    [HttpPost(ClientPortalDefaults.AccountPath)]
    [HttpPost(ClientPortalDefaults.ForgotPasswordPath)]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(PublicBookingDefaults.SmsCodeRateLimitPolicy)]
    public async Task<IActionResult> Email(string? email, [FromForm(Name = ClientPortalDefaults.ReturnParameter)] string? returnPath, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        try
        {
            var id = await dispatcher.SendAsync(new AskAccountEmailCommand(email), cancellationToken);
            return LocalRedirect(ClientPortalDefaults.WithReturn($"{ClientPortalDefaults.AccountPath}/{id}", returnPath));
        }
        catch (ValidationException ex)
        {
            ModelState.AddValidationFailures(ex.Errors);
        }
        catch (PhoneVerificationRateLimitedException)
        {
            ModelState.AddModelError(nameof(AskAccountEmailCommand.Email), localizer["Booking.Public.Validation.TooManyCodesEmail"]);
        }
        catch (VerificationCodeNotSentException notSent)
        {
            await CodeNotSentReply.MarkAsync(HttpContext, notSent);
            ModelState.AddModelError(nameof(AskAccountEmailCommand.Email), localizer[CodeNotSentReply.MessageKey]);
        }

        return View(ViewModelFor(email, returnPath, null));
    }

    [HttpGet(ClientPortalDefaults.AccountPath + "/{id:guid}")]
    public async Task<IActionResult> Code(Guid id, [FromQuery(Name = ClientPortalDefaults.ReturnParameter)] string? returnPath, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        return await dispatcher.SendAsync(new PendingAccountEmailQuery(id), cancellationToken) is { } pending
            ? View(CodeViewModelFor(returnPath, pending, pending.IsUsable ? null : "Booking.Public.Verify.Expired"))
            : NotFound();
    }

    [HttpPost(ClientPortalDefaults.AccountPath + "/{id:guid}")]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(PublicBookingDefaults.CodeVerifyRateLimitPolicy)]
    public async Task<IActionResult> Code(Guid id, string? code, [FromForm(Name = ClientPortalDefaults.ReturnParameter)] string? returnPath, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        if (await dispatcher.SendAsync(new PendingAccountEmailQuery(id), cancellationToken) is not { } pending)
        {
            return NotFound();
        }

        AccountCodeCheck check;
        try
        {
            check = await dispatcher.SendAsync(new ProveAccountEmailCommand(id, code), cancellationToken);
        }
        catch (ValidationException ex)
        {
            ModelState.AddValidationFailures(ex.Errors);
            return View(CodeViewModelFor(returnPath, pending, null));
        }

        var tenantId = tenantContext.TenantId!.Value;
        switch (check.Outcome)
        {
            case PhoneVerificationOutcome.Verified:
                proofs.Write(Response, tenantId, new ClientAccountProof(id));
                return LocalRedirect(ClientPortalDefaults.WithReturn(ClientPortalDefaults.ChoosePasswordPath, returnPath));
            case PhoneVerificationOutcome.AlreadyVerified when proofs.Read(Request, tenantId)?.EmailCodeId == id:
                // The button pressed twice.
                return LocalRedirect(ClientPortalDefaults.WithReturn(ClientPortalDefaults.ChoosePasswordPath, returnPath));
            case PhoneVerificationOutcome.WrongCode:
                ModelState.AddModelError(nameof(ProveAccountEmailCommand.Code), localizer.Plural("Booking.Public.Verify.Wrong", check.AttemptsLeft));
                return View(CodeViewModelFor(returnPath, pending, null));
            case PhoneVerificationOutcome.TooManyAttempts:
                return View(CodeViewModelFor(returnPath, pending, "Booking.Public.Verify.TooMany"));
            case null:
                return NotFound();
            default:
                return View(CodeViewModelFor(returnPath, pending, "Booking.Public.Verify.Expired"));
        }
    }

    /// <summary>"Send again" (ADR 0166): one more code to the same address, whoever it belongs to, and the same page.</summary>
    [HttpPost(ClientPortalDefaults.AccountPath + "/{id:guid}/again")]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(PublicBookingDefaults.SmsCodeRateLimitPolicy)]
    public async Task<IActionResult> Again(Guid id, [FromForm(Name = ClientPortalDefaults.ReturnParameter)] string? returnPath, CancellationToken cancellationToken)
        => await dispatcher.SendAsync(new PendingAccountEmailQuery(id), cancellationToken) is null
            ? NotFound()
            : await this.SendAgainAsync(returnPath, true, () => dispatcher.SendAsync(new SendCodeAgainCommand(id, PhoneVerificationPurpose.ClientAccount), cancellationToken));

    private AccountEmailViewModel ViewModelFor(string? email, string? returnPath, string? flash)
    {
        var forgot = Request.Path.Equals(ClientPortalDefaults.ForgotPasswordPath, StringComparison.OrdinalIgnoreCase);
        return new AccountEmailViewModel(
            forgot ? "ClientPortal.Account.TitleForgot" : "ClientPortal.Account.Title",
            forgot ? "ClientPortal.Account.LeadForgot" : "ClientPortal.Account.Lead",
            forgot ? ClientPortalDefaults.ForgotPasswordPath : ClientPortalDefaults.AccountPath,
            email,
            ClientPortalDefaults.SafeReturn(returnPath),
            ClientPortalDefaults.WithReturn(ClientPortalDefaults.PasswordPath, returnPath),
            flash,
            signIn.ByGoogle && !forgot);
    }

    private static AccountEmailCodeViewModel CodeViewModelFor(string? returnPath, PendingAccountCode pending, string? problemKey)
        => new(pending.MaskedContact, ClientPortalDefaults.SafeReturn(returnPath), ClientPortalDefaults.WithReturn(ClientPortalDefaults.AccountPath, returnPath), problemKey);
}

/// <param name="Flash">Why the visitor is here, when they did not choose to be; null otherwise.</param>
public sealed record AccountEmailViewModel(string TitleKey, string LeadKey, string FormPath, string? Email, string? ReturnPath, string SignInPath, string? Flash, bool ByGoogle);

/// <param name="AnotherEmailPath">Where to type the address again, or to ask for a new code.</param>
/// <param name="ProblemKey">Why this code can no longer be used; null while it can.</param>
public sealed record AccountEmailCodeViewModel(string MaskedEmail, string? ReturnPath, string AnotherEmailPath, string? ProblemKey);