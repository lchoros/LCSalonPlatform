using FluentValidation;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using NodaTime;
using NodaTime.Text;
using Salon.Core.Booking;
using Salon.Core.Cqrs;
using Salon.Core.Payments;
using Salon.Core.Tenancy;
using Salon.Services.Appointments;
using Salon.Services.Booking;
using Salon.Services.Clients;
using Salon.Services.Localization;
using Salon.Web.Framework.Booking;
using Salon.Web.Framework.Booking.Details;
using Salon.Web.Framework.ClientPortal;
using Salon.Web.Framework.Controllers;
using Salon.Web.Framework.Mvc;

namespace Salon.Web.Features.Booking.EnterDetails;

/// <summary>
/// Step 3 of the public flow (ADR 0014): name, phone, optional email, consent. A client who is signed in (ADR 0102)
/// is not asked any of it: the page says who the booking is for and one button books, without a code. Anybody else
/// is offered the sign-in next to the form. A device that has booked here before gets the form prefilled from its own
/// protected cookie (<see cref="IReturningClientCookie"/>); nothing is looked up before the phone is verified, and
/// "Not you?" clears it. The browser that has just booked this very visit is shown its confirmation instead (ADR 0151).
/// </summary>
[RequireTenant]
[Route("book")]
public sealed class EnterDetailsController(
    IDispatcher dispatcher,
    ILocalizationService localizer,
    ITenantContext tenantContext,
    IReturningClientCookie returning,
    IOnlineDepositCheckout deposits,
    IVisitBasket basket,
    IClientSignIn signIn,
    IJustBookedCookie justBooked,
    IProvenEmailCookie provenEmail) : SalonControllerBase
{
    [HttpGet("{serviceId:guid}/details")]
    public async Task<IActionResult> Details(Guid serviceId, string? start, Guid? staff, string? also, string? with, bool forget, bool recheck, CancellationToken cancellationToken)
    {
        var instant = ParseStart(start);
        if (instant is null)
        {
            return Redirect($"/book/{serviceId}");
        }

        // The page may show a name, and Back after booking must ask the salon again (ADR 0151): never kept by a browser.
        Response.Headers.CacheControl = "no-store";
        if (!forget && await BookedHereAsync(serviceId, staff, instant.Value, cancellationToken) is { } done)
        {
            return Redirect(done);
        }

        // The further services of a visit booked as several (ADR 0095); none while that is switched off.
        var extras = basket.Read(also, serviceId);
        var answers = basket.ReadStaff(with, extras.Count);
        var client = await SignedInAsync(cancellationToken);
        var summary = await dispatcher.SendAsync(new BookingSummaryQuery(serviceId, staff, instant.Value, extras, People(answers)) { ClientId = client?.ClientId }, cancellationToken);
        if (summary is null)
        {
            return NotFound();
        }

        var form = new StartBookingCommand(serviceId, InstantPattern.ExtendedIso.Format(instant.Value), staff, null, null, null, null, false, VisitBasket.Write(extras), VisitBasket.WriteStaff(answers));
        var here = DetailsPath(form);

        // Signed in: no form at all.
        if (client is not null)
        {
            return View(new EnterDetailsViewModel(summary, form) { Client = client, SignOutPath = ClientPortalDefaults.SignOutPath, ReturnPath = here, DepositRecheck = recheck });
        }

        // The email address first (ADR 0153); the client comes back signed in, or with the address proven.
        var proven = Proven();
        if (signIn.AsksEmailFirst && summary.CodeByEmail && proven is null)
        {
            return LocalRedirect(StartPath(serviceId, here));
        }

        form = form with { Email = proven?.Email };
        var signInPath = proven is null ? SignInPath(here) : null;
        var changeEmailPath = proven is null ? null : StartPath(serviceId, here) + "&change=true";
        if (forget)
        {
            returning.Forget(Response);
            justBooked.Forget(Response);
            return View(new EnterDetailsViewModel(summary, form) { SignInPath = signInPath, ChangeEmailPath = changeEmailPath });
        }

        var remembered = tenantContext.TenantId is { } tenantId ? returning.Read(Request, tenantId) : null;
        if (remembered is null)
        {
            return View(new EnterDetailsViewModel(summary, form) { SignInPath = signInPath, ChangeEmailPath = changeEmailPath });
        }

        form = form with { FirstName = remembered.FirstName, LastName = remembered.LastName, Phone = remembered.Phone, Email = proven?.Email ?? remembered.Email };
        return View(new EnterDetailsViewModel(summary, form, PrefilledFor: remembered.FirstName) { SignInPath = signInPath, ChangeEmailPath = changeEmailPath });
    }

    [HttpPost("{serviceId:guid}/details")]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(PublicBookingDefaults.SmsCodeRateLimitPolicy)]
    public async Task<IActionResult> Details(Guid serviceId, StartBookingCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var extras = basket.Read(command.Also, serviceId);
        var answers = basket.ReadStaff(command.With, extras.Count);
        // A proven address is the cookie's to say, never the form's (ADR 0153).
        var proven = Proven();
        command = command with { ServiceId = serviceId, Also = VisitBasket.Write(extras), With = VisitBasket.WriteStaff(answers), ProvenEmail = proven?.Email, Email = proven?.Email ?? command.Email };

        var instant = ParseStart(command.Start);
        if (instant is null)
        {
            return Redirect($"/book/{serviceId}");
        }

        // The form of a visit already booked, sent again: no second code.
        if (await BookedHereAsync(serviceId, command.StaffMemberId, instant.Value, cancellationToken) is { } done)
        {
            return Redirect(done);
        }

        var summary = await dispatcher.SendAsync(new BookingSummaryQuery(serviceId, command.StaffMemberId, instant.Value, extras, People(answers)), cancellationToken);
        if (summary is null)
        {
            return NotFound();
        }

        var here = DetailsPath(command);
        var signInPath = proven is null ? SignInPath(here) : null;
        var changeEmailPath = proven is null ? null : StartPath(serviceId, here) + "&change=true";

        // A value that did not even bind is reported by MVC; the rules themselves run in the pipeline.
        if (!ModelState.IsValid)
        {
            return View(new EnterDetailsViewModel(summary, command) { SignInPath = signInPath, ChangeEmailPath = changeEmailPath });
        }

        PublicBookingStart result;
        try
        {
            result = await dispatcher.SendAsync(command, cancellationToken);
        }
        catch (ValidationException ex)
        {
            ModelState.AddValidationFailures(ex.Errors);
            return View(new EnterDetailsViewModel(summary, command) { SignInPath = signInPath, ChangeEmailPath = changeEmailPath });
        }
        catch (PhoneVerificationRateLimitedException ex)
        {
            if (ex.Channel == CodeChannel.Email)
            {
                ModelState.AddModelError(nameof(StartBookingCommand.Email), localizer["Booking.Public.Validation.TooManyCodesEmail"]);
            }
            else
            {
                ModelState.AddModelError(nameof(StartBookingCommand.Phone), localizer["Booking.Public.Validation.TooManyCodes"]);
            }

            return View(new EnterDetailsViewModel(summary, command) { SignInPath = signInPath, ChangeEmailPath = changeEmailPath });
        }
        catch (SlotNoLongerAvailableException ex)
        {
            return View(new EnterDetailsViewModel(summary, command, SlotTaken: true) { SignInPath = signInPath, ChangeEmailPath = changeEmailPath, AlreadyBooked = ex is ClientAlreadyBookedException, TooManyUpcoming = ex is TooManyUpcomingVisitsException });
        }
        catch (NoLongerBookableException)
        {
            return View(new EnterDetailsViewModel(summary, command, SlotTaken: true) { SignInPath = signInPath, ChangeEmailPath = changeEmailPath, NoLongerBookable = true });
        }
        catch (VerificationCodeNotSentException notSent)
        {
            // The provider failed for a moment (ADR 0120): the same form, what was typed, and the button again.
            await CodeNotSentReply.MarkAsync(HttpContext, notSent);
            ModelState.AddModelError(string.Empty, localizer[CodeNotSentReply.MessageKey]);
            return View(new EnterDetailsViewModel(summary, command) { SignInPath = signInPath, ChangeEmailPath = changeEmailPath });
        }

        // Valid details: remember them on this device only (what the client just typed, nothing from the salon's records).
        if (tenantContext.TenantId is { } tenantId)
        {
            returning.Write(Response, new ReturningClient(tenantId, command.FirstName ?? string.Empty, command.LastName ?? string.Empty, command.Phone ?? string.Empty, command.Email));
        }

        if (result.RequiresVerification)
        {
            return Redirect($"/book/verify/{result.VerificationId}");
        }

        if (result.ClientId is { } clientId)
        {
            signIn.Start(Response, clientId, proven?.StaySignedIn ?? false);
            provenEmail.Forget(Response);
        }

        // Not booked: the salon asks this client for more than the form said, so they see it first (ADR 0170).
        return result.AppointmentId is { } booked
            ? ToConfirmation(booked, result.Deposit)
            : LocalRedirect($"{here}&{PublicBookingDefaults.RecheckParameter}=true");
    }

    /// <summary>
    /// The one button of a signed-in client (ADR 0102). Who is booking comes from their own cookie and never from the
    /// form; without a sign-in that stands the client is sent back to the step, which then asks as it asks anybody.
    /// </summary>
    [HttpPost("{serviceId:guid}/confirm")]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(PublicBookingDefaults.SmsCodeRateLimitPolicy)]
    public async Task<IActionResult> Confirm(Guid serviceId, BookSignedInForm posted, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(posted);
        var instant = ParseStart(posted.Start);
        if (instant is null)
        {
            return Redirect($"/book/{serviceId}");
        }

        // The button pressed twice, or pressed again after going back.
        if (await BookedHereAsync(serviceId, posted.StaffMemberId, instant.Value, cancellationToken) is { } done)
        {
            return Redirect(done);
        }

        var extras = basket.Read(posted.Also, serviceId);
        var answers = basket.ReadStaff(posted.With, extras.Count);
        var form = new StartBookingCommand(serviceId, InstantPattern.ExtendedIso.Format(instant.Value), posted.StaffMemberId, null, null, null, null, posted.MarketingConsent, VisitBasket.Write(extras), VisitBasket.WriteStaff(answers));
        var here = DetailsPath(form);

        var session = signIn.Current(Request);
        var client = await SignedInAsync(cancellationToken);
        var summary = await dispatcher.SendAsync(new BookingSummaryQuery(serviceId, posted.StaffMemberId, instant.Value, extras, People(answers)) { ClientId = client?.ClientId }, cancellationToken);
        if (summary is null)
        {
            return NotFound();
        }

        if (session is null || client is null)
        {
            return LocalRedirect(here);
        }

        Guid? booked;
        try
        {
            booked = await dispatcher.SendAsync(new BookSignedInCommand(session.ClientId, session.IssuedAt, serviceId, form.Start, posted.StaffMemberId, posted.MarketingConsent, form.Also, form.With), cancellationToken);
        }
        catch (SlotNoLongerAvailableException ex)
        {
            Response.Headers.CacheControl = "no-store";
            return View(nameof(Details), new EnterDetailsViewModel(summary, form, SlotTaken: true) { Client = client, SignOutPath = ClientPortalDefaults.SignOutPath, ReturnPath = here, AlreadyBooked = ex is ClientAlreadyBookedException, TooManyUpcoming = ex is TooManyUpcomingVisitsException });
        }
        catch (NoLongerBookableException)
        {
            Response.Headers.CacheControl = "no-store";
            return View(nameof(Details), new EnterDetailsViewModel(summary, form, SlotTaken: true) { Client = client, SignOutPath = ClientPortalDefaults.SignOutPath, ReturnPath = here, NoLongerBookable = true });
        }

        if (booked is not { } appointmentId)
        {
            // Taken back between the page and the button (signed out elsewhere, the number changed): ask as anybody is asked.
            signIn.Clear(Request, Response);
            return LocalRedirect(here);
        }

        return ToConfirmation(appointmentId);
    }

    /// <summary>
    /// Booked. This browser remembers the visit for the way back (ADR 0151).
    /// </summary>
    private RedirectResult ToConfirmation(Guid appointmentId, DepositChange deposit = DepositChange.None)
    {
        if (tenantContext.TenantId is { } tenantId)
        {
            justBooked.Write(Response, tenantId, appointmentId);
        }

        return Redirect(PublicBookingDefaults.AfterBookingPath(appointmentId, deposits.IsAvailable, deposit));
    }

    /// <summary>The confirmation of this very visit when this browser booked it and it still stands (ADR 0151); else null.</summary>
    private async Task<string?> BookedHereAsync(Guid serviceId, Guid? staffMemberId, Instant start, CancellationToken cancellationToken)
        => tenantContext.TenantId is { } tenantId
            && justBooked.Read(Request, tenantId) is { } appointmentId
            && await dispatcher.SendAsync(new StandingVisitQuery(appointmentId, serviceId, staffMemberId, start), cancellationToken)
            ? PublicBookingDefaults.DonePath(appointmentId)
            : null;

    /// <summary>
    /// The client this browser is signed in as, or null. A cookie whose card no longer stands behind it is removed, so
    /// the next page does not ask the database again.
    /// </summary>
    private async Task<SignedInAs?> SignedInAsync(CancellationToken cancellationToken)
    {
        if (signIn.Current(Request) is not { } session)
        {
            return null;
        }

        var client = await dispatcher.SendAsync(new SignedInClientQuery(session.ClientId, session.IssuedAt), cancellationToken);
        if (client is null)
        {
            signIn.Clear(Request, Response);
            return null;
        }

        signIn.Slide(Response, session);
        return new SignedInAs(session.ClientId, $"{client.FirstName} {client.LastName}".Trim(), PhoneNumber.Mask(client.PhoneE164), client.MarketingConsent) { MaskedEmail = client.Email is { } address ? EmailAddress.Mask(address) : null };
    }

    /// <summary>The address this browser proved a moment ago (ADR 0153); null while bookings do not ask for it first.</summary>
    private ProvenEmail? Proven()
        => signIn.AsksEmailFirst && tenantContext.TenantId is { } tenantId ? provenEmail.Read(Request, tenantId) : null;

    private static string StartPath(Guid serviceId, string here) => ClientPortalDefaults.WithReturn($"/book/{serviceId}/start", here);

    /// <summary>Where "sign in" leads, with the way back to this step; null while the salon's clients cannot sign in.</summary>
    private string? SignInPath(string here) => signIn.PathFrom(here);

    /// <summary>This step's own address for what was chosen: where a sign-in, a sign-out or a lapsed session comes back to.</summary>
    private static string DetailsPath(StartBookingCommand form)
        => PublicBookingDefaults.DetailsPath(form.ServiceId, form.Start, form.StaffMemberId, form.Also, form.With);

    /// <summary>The answers as people: an id is a person, anything else is "anyone" (ADR 0096).</summary>
    private static List<Guid?> People(IReadOnlyList<string?> answers) => [.. answers.Select(a => Guid.TryParse(a, out var person) ? person : (Guid?)null)];

    private static Instant? ParseStart(string? start)
    {
        if (string.IsNullOrWhiteSpace(start))
        {
            return null;
        }

        var parsed = InstantPattern.ExtendedIso.Parse(start.Trim());
        return parsed.Success ? parsed.Value : null;
    }
}

/// <summary>What the signed-in client's button posts: the slot and the tick. Nobody's name or number is in it.</summary>
public sealed record BookSignedInForm(string? Start, Guid? StaffMemberId, bool MarketingConsent, string? Also = null, string? With = null);

/// <summary>Who the page says the booking is for (ADR 0102): the card's name and the number with its middle hidden.</summary>
/// <param name="ClientId">The card itself, for the deposit; never put into the page.</param>
/// <param name="HasMarketingConsent">The card already carries the consent, so the tick is not shown again.</param>
public sealed record SignedInAs(Guid ClientId, string Name, string MaskedPhone, bool HasMarketingConsent)
{
    /// <summary>The card's address with its name hidden; the confirmation goes there (ADR 0150). Null when the card has none.</summary>
    public string? MaskedEmail { get; init; }

    /// <summary>The sentence that says where the confirmation goes, and the place it names.</summary>
    public string ConfirmationKey => MaskedEmail is null ? "Booking.Public.SignedIn.TextTo" : "Booking.Public.SignedIn.EmailTo";

    public string ConfirmationTo => MaskedEmail ?? MaskedPhone;
}

/// <param name="PrefilledFor">The remembered first name when the form came from the device's cookie; null otherwise.</param>
public sealed record EnterDetailsViewModel(BookingSummary Summary, StartBookingCommand Form, bool SlotTaken = false, string? PrefilledFor = null)
{
    /// <summary>The signed-in client; null shows the form.</summary>
    public SignedInAs? Client { get; init; }

    /// <summary>Where "sign in" leads, with the way back to this step; null when the salon's clients cannot sign in.</summary>
    public string? SignInPath { get; init; }

    /// <summary>True when that sign-in is by the emailed link (ADR 0140), not by a texted code: the offer says so.</summary>
    public bool SignInByEmail => SignInPath?.StartsWith(ClientPortalDefaults.LinkPagePath, StringComparison.Ordinal) == true;

    /// <summary>The resource key of what the offer says about that sign-in: a password (ADR 0159), an emailed link or a texted code.</summary>
    public string SignInLeadKey => SignInPath?.StartsWith(ClientPortalDefaults.PasswordPath, StringComparison.Ordinal) == true
        ? "Booking.Public.SignIn.LeadPassword"
        : SignInByEmail ? "Booking.Public.SignIn.LeadEmail" : "Booking.Public.SignIn.Lead";

    /// <summary>
    /// The address was proven before the form (ADR 0153): it is shown, not asked, and this is where another is typed.
    /// Null when the form asks for it.
    /// </summary>
    public string? ChangeEmailPath { get; init; }

    /// <summary>What the button says: a code only when one will be sent.</summary>
    public string SubmitKey => Summary.RequireSmsVerification && ChangeEmailPath is null ? "Booking.Public.SendCode" : "Booking.Public.Book";

    /// <summary>Where "not you?" posts.</summary>
    public string? SignOutPath { get; init; }

    /// <summary>This step's own address, for the sign-out to come back to.</summary>
    public string? ReturnPath { get; init; }

    /// <summary>The client comes from the code, which showed that their deposit is higher than the page had said (ADR 0170): it is said that nothing is booked yet.</summary>
    public bool DepositRecheck { get; init; }

    /// <summary>The time was refused because the client already has a visit then (ADR 0135), not because it went.</summary>
    public bool AlreadyBooked { get; init; }

    /// <summary>Refused because a new client holds as many upcoming visits as the salon allows (ADR 0149): no other time is offered.</summary>
    public bool TooManyUpcoming { get; init; }

    /// <summary>Refused because the service or the person was switched off meanwhile, not because the time went.</summary>
    public bool NoLongerBookable { get; init; }

    /// <summary>The sentence <see cref="SlotTaken"/> shows.</summary>
    public string TakenKey => NoLongerBookable ? "Booking.Public.NoLongerBookable" : TooManyUpcoming ? "Booking.Public.TooManyUpcoming" : AlreadyBooked ? "Booking.Public.AlreadyBooked" : "Booking.Public.SlotTaken";

    /// <summary>Where the way on beside it leads: the times again, or the list of services when it may be the service that went.</summary>
    public string PickAgainPath => NoLongerBookable ? "/book" : Form.Also is { } also ? $"/book/{Form.ServiceId}?also={also}" : $"/book/{Form.ServiceId}";

    /// <summary>What the way on says.</summary>
    public string PickAgainKey => NoLongerBookable ? "Booking.Public.Verify.StartAgain" : "Booking.Public.Verify.PickAnother";
}