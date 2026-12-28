using NodaTime;
using Salon.Core.Appointments;
using Salon.Core.Booking;
using Salon.Core.Domain;
using Salon.Core.Payments;
using Salon.Services.Availability;

namespace Salon.Services.Booking;

/// <summary>
/// The client-facing booking flow (ADR 0014) for the current tenant: start a booking (which sends an SMS code when
/// <see cref="Core.Settings.BookingSettings.RequireSmsVerification"/> is on (by text or, while text codes are off, by email: ADR 0149), or books at once when it is off), verify the
/// code and book, show a confirmation, and cancel by the secret link. Clients are found or created by normalised phone
/// through the client service; appointments go through <see cref="Appointments.IBookingService"/> with
/// <see cref="AppointmentSource.Online"/>. Called from commands, everything shares the pipeline's transaction (ADR 0003).
/// </summary>
public interface IPublicBookingService
{
    /// <summary>
    /// Validates the request against the salon (service active, phone normalisable with the salon's country), then either
    /// stores a <see cref="Core.Booking.PhoneVerification"/> carrying the booking and sends the code, or — with SMS
    /// verification off — books immediately. Throws <see cref="ArgumentException"/> for bad input,
    /// <see cref="PhoneVerificationRateLimitedException"/> after <see cref="Core.Booking.PhoneVerificationRules.MaxCodesPerPhone"/>
    /// codes to one number in an hour, and <see cref="Appointments.SlotNoLongerAvailableException"/> on the immediate path.
    /// Throws <see cref="Appointments.NoLongerBookableException"/> when the service or the person was switched off meanwhile.
    /// With <paramref name="provenEmail"/>, the address the caller has seen proven (ADR 0153), a code by email would prove
    /// nothing new: the booking is made at once. A number on another client's card is still proven by a text. When the
    /// card then found asks for a higher deposit than the form showed, nothing is booked (<see cref="PublicBookingStart.MustConfirmDeposit"/>).
    /// </summary>
    Task<PublicBookingStart> StartAsync(PublicBookingRequest request, string? provenEmail = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Books at once for a client who has signed in with a code (ADR 0102): the number was proven then, so no code is
    /// sent now and the name and number come from the card. The answer is the appointment, or null when the sign-in
    /// no longer stands (signed out, number changed, card erased or merged). Throws
    /// <see cref="Appointments.SlotNoLongerAvailableException"/> when the time has gone, and
    /// <see cref="Appointments.NoLongerBookableException"/> when the service or the person was switched off meanwhile.
    /// </summary>
    Task<Guid?> BookForClientAsync(PublicBookingForClientRequest request, CancellationToken cancellationToken = default);

    /// <summary>What the verify page shows: the masked phone and whether the row is still usable. Null when the id is not this salon's.</summary>
    Task<PendingVerification?> GetVerificationAsync(Guid verificationId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Checks the code and, when it is right, finds or creates the client and books the appointment the row carries. A
    /// wrong code counts an attempt and is persisted; the right code on a row that already booked returns that booking.
    /// Never throws for a client mistake: the outcome says what happened.
    /// </summary>
    /// <param name="canConfirmDeposit">
    /// The caller can sign the client in and show them the visit again (ADR 0170): then a deposit higher than the one
    /// shown before the code is answered with <see cref="PublicBookingVerificationOutcome.ConfirmDeposit"/> and nothing is booked.
    /// </param>
    Task<PublicBookingVerification> VerifyAndBookAsync(Guid verificationId, string? code, string? provenEmail = null, bool canConfirmDeposit = false, CancellationToken cancellationToken = default);

    /// <summary>The confirmation of an online booking; null for an unknown id or an appointment made in the admin.</summary>
    Task<PublicAppointment?> FindAsync(Guid appointmentId, CancellationToken cancellationToken = default);

    /// <summary>The appointment behind a cancel link; null for an unknown or malformed token.</summary>
    Task<PublicAppointment?> FindByTokenAsync(string? publicToken, CancellationToken cancellationToken = default);

    /// <summary>Cancels as <see cref="AppointmentStatus.CancelledByClient"/> when the token is known, the appointment is still active and has not started.</summary>
    Task<PublicCancellation> CancelByTokenAsync(string? publicToken, CancellationToken cancellationToken = default);

    /// <summary>
    /// Moves the appointment behind a link to <paramref name="newStart"/> when it is still active and has not started
    /// (ADR 0021). <paramref name="staffMemberId"/> null means "anyone": the person free at that time is chosen. Asking
    /// for the time and person the appointment already has is a success that changes nothing, so a double submit is safe.
    /// </summary>
    Task<PublicReschedule> RescheduleByTokenAsync(string? publicToken, Guid? staffMemberId, Instant newStart, CancellationToken cancellationToken = default);
}

/// <summary>What the details form collects, plus the slot chosen one step earlier. Text is trimmed and normalised by the service.</summary>
/// <param name="StaffMemberId">Null for "anyone available"; the person is chosen when the booking is made.</param>
/// <param name="ConsentWording">The exact consent text shown; required when <paramref name="MarketingConsent"/> is true.</param>
public sealed record PublicBookingRequest(
    Guid ServiceId,
    Guid? StaffMemberId,
    Instant Start,
    string FirstName,
    string LastName,
    string Phone,
    string? Email,
    bool MarketingConsent,
    string? ConsentWording,
    IReadOnlyList<Guid>? ExtraServiceIds = null,
    IReadOnlyList<Guid?>? ExtraStaffIds = null)
{
    /// <summary>Every service of the visit in order: <see cref="ServiceId"/> first, then the further ones (ADR 0095).</summary>
    public IReadOnlyList<Guid> AllServiceIds => [ServiceId, .. ExtraServiceIds ?? []];

    /// <summary>Keeps the phone and email out of any log line that prints the request.</summary>
    public override string ToString() => $"{nameof(PublicBookingRequest)} {{ ServiceId = {ServiceId}, Start = {Start} }}";
}

/// <summary>The slot chosen one step earlier, for the client a session hangs on (ADR 0102). Nothing is typed, so nothing personal is here.</summary>
/// <param name="ClientId">The card, from the client's own cookie.</param>
/// <param name="SignedInAt">When the code was entered; a sign-in taken back since then books nothing.</param>
/// <param name="ConsentWording">The exact consent text shown; required when <paramref name="MarketingConsent"/> is true.</param>
public sealed record PublicBookingForClientRequest(
    Guid ClientId,
    Instant SignedInAt,
    Guid ServiceId,
    Guid? StaffMemberId,
    Instant Start,
    bool MarketingConsent,
    string? ConsentWording,
    IReadOnlyList<Guid>? ExtraServiceIds = null,
    IReadOnlyList<Guid?>? ExtraStaffIds = null)
{
    /// <summary>Every service of the visit in order: <see cref="ServiceId"/> first, then the further ones (ADR 0095).</summary>
    public IReadOnlyList<Guid> AllServiceIds => [ServiceId, .. ExtraServiceIds ?? []];
}

/// <summary>Either a verification to complete (<see cref="VerificationId"/>) or, with SMS verification off, the booking itself.</summary>
public sealed record PublicBookingStart(Guid? VerificationId, Guid? AppointmentId)
{
    public bool RequiresVerification => VerificationId is not null;

    /// <summary>The client to sign in after a booking on a proven address (ADR 0153); null when nothing was proven.</summary>
    public Guid? ClientId { get; init; }

    /// <summary>How the deposit asked compares with the one shown before; told only to a client who has proven their card (ADR 0170).</summary>
    public DepositChange Deposit { get; init; }

    /// <summary>Nothing is booked yet: <see cref="ClientId"/> is signed in and sees the higher deposit first (ADR 0170).</summary>
    public bool MustConfirmDeposit => VerificationId is null && AppointmentId is null;
}

/// <param name="PhoneE164">The number the code went to; the page masks it.</param>
/// <param name="AppointmentId">Set once the row has booked; the page then goes straight to the confirmation.</param>
/// <param name="Channel">How the code went (ADR 0149); the page names the number or the address accordingly.</param>
/// <param name="Email">The address an emailed code went to; the page masks it.</param>
public sealed record PendingVerification(Guid Id, string PhoneE164, Guid ServiceId, Guid? AppointmentId, bool IsUsable, int AttemptsLeft, CodeChannel Channel = CodeChannel.Text, string? Email = null)
{
    /// <summary>Where the code went, with its middle hidden for the page: the address for an emailed code, else the number.</summary>
    public string SentTo => Channel == CodeChannel.Email && Email is not null ? Clients.EmailAddress.Mask(Email) : Clients.PhoneNumber.Mask(PhoneE164);
}

public enum PublicBookingVerificationOutcome
{
    Booked = 1,
    WrongCode = 2,
    Expired = 3,
    TooManyAttempts = 4,
    SlotTaken = 5,
    NotFound = 6,

    /// <summary>The client already has another visit at that time (ADR 0135): they pick another time, told why.</summary>
    AlreadyBooked = 7,

    /// <summary>A new client already holds as many upcoming visits as the salon allows (ADR 0149): another time will not help.</summary>
    TooManyUpcoming = 8,

    /// <summary>The service or the person was switched off since the code was sent: the client chooses again from the services.</summary>
    NoLongerBookable = 9,

    /// <summary>
    /// The code was right, and the salon asks this client for a higher deposit than the one shown before (ADR 0170).
    /// Nothing is booked: the client is signed in and confirms the visit with the amount in front of them.
    /// </summary>
    ConfirmDeposit = 10,
}

/// <param name="ServiceId">For the "pick another time" link when the slot is gone or the row is dead.</param>
/// <param name="ClientId">
/// The client the booking was made for, set only by the call in which the code was found right (ADR 0102). A repeated
/// post of a row that already booked answers <see cref="PublicBookingVerificationOutcome.Booked"/> without it: the
/// address alone must never sign anybody in.
/// </param>
public sealed record PublicBookingVerification(PublicBookingVerificationOutcome Outcome, Guid? AppointmentId = null, int AttemptsLeft = 0, Guid? ServiceId = null, Guid? ClientId = null)
{
    /// <summary>How the deposit asked compares with the one shown before; told only to a client who has proven their card (ADR 0170).</summary>
    public DepositChange Deposit { get; init; }

    /// <summary>What was chosen, to be shown again for <see cref="PublicBookingVerificationOutcome.ConfirmDeposit"/>; null otherwise.</summary>
    public ChosenVisit? Chosen { get; init; }
}

/// <summary>A visit as it was chosen, before it is booked.</summary>
/// <param name="Parts">Each service in order with the person chosen for it, or nobody for "anyone".</param>
public sealed record ChosenVisit(IReadOnlyList<VisitPart> Parts, Instant Start);

/// <summary>What a client may see about their own booking: no names of other people, no price breakdown, no notes.</summary>
/// <param name="Deposit">The deposit the booking asks for (ADR 0023); null when none.</param>
public sealed record PublicAppointment(
    Guid Id,
    Guid ServiceId,
    string ServiceName,
    Guid StaffMemberId,
    string StaffName,
    Instant Start,
    Instant End,
    Money Price,
    AppointmentStatus Status,
    string PublicToken,
    Money? Deposit = null)
{
    /// <summary>
    /// How many services the visit holds (ADR 0095). For more than one, <see cref="ServiceName"/> names them all,
    /// <see cref="Start"/> and <see cref="End"/> span the visit, and <see cref="Price"/> and <see cref="Deposit"/> are sums.
    /// </summary>
    public int ServiceCount { get; init; } = 1;

    public bool IsActive => AppointmentStateMachine.IsActive(Status);
}

public enum PublicCancellationOutcome
{
    Cancelled = 1,
    NotFound = 2,
    AlreadyCancelled = 3,
    TooLate = 4,
}

public sealed record PublicCancellation(PublicCancellationOutcome Outcome, PublicAppointment? Appointment = null);

public enum PublicRescheduleOutcome
{
    Moved = 1,
    NotFound = 2,
    NotActive = 3,
    TooLate = 4,
    SlotTaken = 5,

    /// <summary>The new time overlaps another of the client's own visits (ADR 0135).</summary>
    AlreadyBooked = 6,
}

/// <param name="Appointment">The appointment as it is after the call (moved or untouched); null when the link is unknown.</param>
public sealed record PublicReschedule(PublicRescheduleOutcome Outcome, PublicAppointment? Appointment = null);