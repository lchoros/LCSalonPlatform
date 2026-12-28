using FluentValidation;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using NodaTime.Text;
using Salon.Core.Booking;
using Salon.Core.Cqrs;
using Salon.Core.Payments;
using Salon.Core.Tenancy;
using Salon.Services.Booking;
using Salon.Services.Clients;
using Salon.Services.Localization;
using Salon.Web.Framework.Booking;
using Salon.Web.Framework.Booking.Code;
using Salon.Web.Framework.ClientPortal;
using Salon.Web.Framework.Controllers;
using Salon.Web.Framework.Mvc;

namespace Salon.Web.Features.Booking.VerifyCode;

/// <summary>
/// Step 4 at <c>/book/verify/{id}</c> (ADR 0014): the six-digit code. The id in the URL is the only state; the row it
/// names belongs to this salon or does not exist. A right code books and lands on the confirmation; a wrong one says how
/// many attempts remain; a dead or expired row offers to start again. The POST is anti-forgery protected and rate-limited per address.
/// The right code has also proven the number, so it signs the client in where the salon's clients can sign in
/// (ADR 0102): a first booking is all the registering there is.
/// </summary>
[RequireTenant]
[Route("book/verify")]
public sealed class VerifyCodeController(IDispatcher dispatcher, ILocalizationService localizer, IOnlineDepositCheckout deposits, IClientSignIn signIn, ITenantContext tenantContext, IJustBookedCookie justBooked, IProvenEmailCookie provenEmail) : SalonControllerBase
{
    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Verify(Guid id, CancellationToken cancellationToken, bool stay = true)
    {
        var pending = await dispatcher.SendAsync(new PendingVerificationQuery(id), cancellationToken);
        if (pending is null)
        {
            return NotFound();
        }

        // Back after booking must ask again, and land on the confirmation (ADR 0151).
        Response.Headers.CacheControl = "no-store";
        if (pending.AppointmentId is { } appointmentId)
        {
            return Redirect($"/book/done/{appointmentId}");
        }

        return View(ViewModelFor(pending, pending.IsUsable ? VerifyState.Open : VerifyState.StartAgain, staySignedIn: stay));
    }

    /// <summary>"Send again" (ADR 0166): one more code for this booking, and the same page.</summary>
    [HttpPost("{id:guid}/again")]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(PublicBookingDefaults.SmsCodeRateLimitPolicy)]
    public async Task<IActionResult> Again(Guid id, bool staySignedIn, CancellationToken cancellationToken)
        => await dispatcher.SendAsync(new PendingVerificationQuery(id), cancellationToken) is null
            ? NotFound()
            : await this.SendAgainAsync(null, staySignedIn || !signIn.IsOffered, () => dispatcher.SendAsync(new SendCodeAgainCommand(id, PhoneVerificationPurpose.Booking), cancellationToken));

    [HttpPost("{id:guid}")]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(PublicBookingDefaults.CodeVerifyRateLimitPolicy)]
    public async Task<IActionResult> Verify(Guid id, VerifyCodeForm form, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(form);
        var pending = await dispatcher.SendAsync(new PendingVerificationQuery(id), cancellationToken);
        if (pending is null)
        {
            return NotFound();
        }

        PublicBookingVerification result;
        try
        {
            result = await dispatcher.SendAsync(new VerifyCodeCommand(id, form.Code, ProvenEmail()) { CanConfirmDeposit = signIn.IsOffered }, cancellationToken);
        }
        catch (ValidationException ex)
        {
            ModelState.AddValidationFailures(ex.Errors);
            return View(ViewModelFor(pending, VerifyState.Open, staySignedIn: form.StaySignedIn));
        }

        switch (result.Outcome)
        {
            case PublicBookingVerificationOutcome.Booked:
                // Only the call that found the code right names the client; a repeated post of the address signs nobody in.
                if (result.ClientId is { } clientId)
                {
                    signIn.Start(Response, clientId, form.StaySignedIn);
                }

                // The way back to the details of this visit leads to its confirmation (ADR 0151).
                if (result.AppointmentId is { } visit && tenantContext.TenantId is { } tenantId)
                {
                    justBooked.Write(Response, tenantId, visit);
                }

                // The address proven before the form (ADR 0153) has done its work.
                provenEmail.Forget(Response);

                return Redirect(PublicBookingDefaults.AfterBookingPath(result.AppointmentId!.Value, deposits.IsAvailable, result.Deposit));
            case PublicBookingVerificationOutcome.ConfirmDeposit when result is { ClientId: { } known, Chosen: { } chosen }:
                // Signed in, and back to the visit they chose with their own deposit in front of them (ADR 0170).
                signIn.Start(Response, known, form.StaySignedIn);
                provenEmail.Forget(Response);
                return LocalRedirect(RecheckPath(chosen));
            case PublicBookingVerificationOutcome.WrongCode:
                ModelState.AddModelError(nameof(VerifyCodeForm.Code), localizer.Plural("Booking.Public.Verify.Wrong", result.AttemptsLeft));
                return View(ViewModelFor(pending, VerifyState.Open, staySignedIn: form.StaySignedIn));
            case PublicBookingVerificationOutcome.Expired:
                return View(ViewModelFor(pending, VerifyState.StartAgain, localizer["Booking.Public.Verify.Expired"]));
            case PublicBookingVerificationOutcome.TooManyAttempts:
                return View(ViewModelFor(pending, VerifyState.StartAgain, localizer["Booking.Public.Verify.TooMany"]));
            case PublicBookingVerificationOutcome.SlotTaken:
                return View(ViewModelFor(pending, VerifyState.PickAnother, localizer["Booking.Public.SlotTaken"]));
            case PublicBookingVerificationOutcome.AlreadyBooked:
                return View(ViewModelFor(pending, VerifyState.PickAnother, localizer["Booking.Public.AlreadyBooked"]));
            case PublicBookingVerificationOutcome.TooManyUpcoming:
                return View(ViewModelFor(pending, VerifyState.Refused, localizer["Booking.Public.TooManyUpcoming"]));
            case PublicBookingVerificationOutcome.NoLongerBookable:
                return View(ViewModelFor(pending, VerifyState.ChooseAgain, localizer["Booking.Public.NoLongerBookable"]));
            case PublicBookingVerificationOutcome.NotFound:
                return NotFound();
            default:
                throw new InvalidOperationException($"Unexpected verification outcome {result.Outcome}.");
        }
    }

    /// <summary>The last step for the visit that was chosen, which says that the deposit is another one.</summary>
    private static string RecheckPath(ChosenVisit chosen)
    {
        var further = chosen.Parts.Skip(1).ToList();
        return PublicBookingDefaults.DetailsPath(
            chosen.Parts[0].ServiceId,
            InstantPattern.ExtendedIso.Format(chosen.Start),
            chosen.Parts[0].StaffMemberId,
            VisitBasket.Write(further.Select(p => p.ServiceId)),
            VisitBasket.WriteStaff(further.Select(p => p.StaffMemberId?.ToString() ?? PublicBookingDefaults.AnyStaff)))
            + $"&{PublicBookingDefaults.RecheckParameter}=true";
    }

    private string? ProvenEmail()
        => signIn.AsksEmailFirst && tenantContext.TenantId is { } tenantId ? provenEmail.Read(Request, tenantId)?.Email : null;

    private VerifyCodeViewModel ViewModelFor(PendingVerification pending, VerifyState state, string? message = null, bool staySignedIn = true)
        => new(pending.Id, pending.SentTo, pending.ServiceId, state, message ?? (state == VerifyState.StartAgain ? localizer["Booking.Public.Verify.Expired"] : null))
        {
            ByEmail = pending.Channel == CodeChannel.Email,
            OffersStaySignedIn = signIn.IsOffered,
            StaySignedIn = staySignedIn,
        };
}

/// <summary>The code as posted. Bound by MVC; the rule lives in <see cref="VerifyCodeValidator"/>.</summary>
/// <param name="StaySignedIn">The tick "keep me signed in on this device" (ADR 0102); a form without it means no.</param>
public sealed record VerifyCodeForm(string? Code, bool StaySignedIn = false);

public enum VerifyState
{
    /// <summary>The row can still take a code.</summary>
    Open,

    /// <summary>Dead or expired: back to the details form.</summary>
    StartAgain,

    /// <summary>Verified, but the slot went: back to the time picker.</summary>
    PickAnother,

    /// <summary>Verified, but the service or the person was switched off: back to the list of services.</summary>
    ChooseAgain,

    /// <summary>Not booked, and another time or code would not change it (ADR 0149): only the sentence is shown.</summary>
    Refused,
}

/// <param name="SentTo">Where the code went, the number or the email address (ADR 0149), with the middle hidden.</param>
/// <param name="Message">A localized explanation shown when <paramref name="State"/> is not <see cref="VerifyState.Open"/>.</param>
public sealed record VerifyCodeViewModel(Guid VerificationId, string SentTo, Guid ServiceId, VerifyState State, string? Message)
{
    /// <summary>True when the code went by email (ADR 0149).</summary>
    public bool ByEmail { get; init; }

    /// <summary>Where the way on leads: the times of the service, or the list of services when it may be the service that went.</summary>
    public string AgainPath => State == VerifyState.ChooseAgain ? "/book" : $"/book/{ServiceId}";

    /// <summary>What the way on says.</summary>
    public string AgainKey => State == VerifyState.PickAnother ? "Booking.Public.Verify.PickAnother" : "Booking.Public.Verify.StartAgain";

    /// <summary>The sentence that says where the code went.</summary>
    public string SentKey => ByEmail ? "Booking.Public.Verify.SentByEmail" : "Booking.Public.Verify.Sent";

    /// <summary>The heading, which names the text or the email.</summary>
    public string TitleKey => ByEmail ? "Booking.Public.Verify.TitleEmail" : "Booking.Public.Verify.Title";

    /// <summary>Whether the tick is shown at all: only where the salon's clients can sign in.</summary>
    public bool OffersStaySignedIn { get; init; }

    /// <summary>The tick as the page shows it: on at first, then as the client left it.</summary>
    public bool StaySignedIn { get; init; } = true;
}