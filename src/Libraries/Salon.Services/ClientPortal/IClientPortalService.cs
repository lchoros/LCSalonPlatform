using NodaTime;
using Salon.Services.Booking;
using Salon.Services.Payments;

namespace Salon.Services.ClientPortal;

/// <summary>
/// "My bookings" for a salon's client (ADR 0083): no password and no account. The client proves a mobile number with
/// the same one-time text message code a booking uses (ADR 0014) and may then see the visits still ahead of them at
/// this salon. Nothing here says whether a number is known: asking for a code looks the same either way, and a code
/// that does not open the door is refused in one wording whatever the reason. Everything reads through the tenant
/// filter, so another salon's rows do not exist here.
/// </summary>
public interface IClientPortalService
{
    /// <summary>
    /// Stores a row for the number and, only when the salon has a client card with it, texts the code. The answer is
    /// the row's id in both cases; a number nobody knows gets a row that no code can ever prove. Throws
    /// <see cref="ArgumentException"/> for a number that cannot be read and
    /// <see cref="Booking.PhoneVerificationRateLimitedException"/> after
    /// <see cref="Core.Booking.PhoneVerificationRules.MaxCodesPerPhone"/> codes to one number in an hour, counted
    /// together with booking codes and whether or not the number is known.
    /// </summary>
    Task<Guid> RequestCodeAsync(string? phone, CancellationToken cancellationToken = default);

    /// <summary>What the code page shows; null when the id is not a sign-in of this salon.</summary>
    Task<ClientPortalPendingCode?> FindPendingAsync(Guid verificationId, CancellationToken cancellationToken = default);

    /// <summary>"Send again" (ADR 0166). Like asking the first time, the answer says nothing about whether the number is known.</summary>
    Task<CodeAgainOutcome> SendCodeAgainAsync(Guid verificationId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Checks the code. A wrong one counts an attempt; a row that is expired, used up or already spent never opens the
    /// door. The caller is told only <see cref="ClientPortalSignInOutcome.Refused"/> for all of these.
    /// </summary>
    Task<ClientPortalSignIn> VerifyAsync(Guid verificationId, string? code, CancellationToken cancellationToken = default);

    /// <summary>
    /// The visits that have not started yet and still hold their time, of every client card that carries the number
    /// of card <paramref name="clientId"/>, soonest first. Null when the session no longer stands, as
    /// <see cref="FindClientAsync"/> says.
    /// </summary>
    Task<IReadOnlyList<ClientPortalVisit>?> GetUpcomingVisitsAsync(Guid clientId, Instant signedInAt, CancellationToken cancellationToken = default);

    /// <summary>
    /// The visits of the last <see cref="ClientPortalService.PastMonths"/> months that have started, newest first, at
    /// most <see cref="ClientPortalService.MaxPastVisits"/>, of every client card with the number of card
    /// <paramref name="clientId"/> (ADR 0113): what, with whom, when, and how it ended. Null when the session no longer
    /// stands, as <see cref="FindClientAsync"/> says.
    /// </summary>
    Task<IReadOnlyList<ClientPortalPastVisit>?> GetPastVisitsAsync(Guid clientId, Instant signedInAt, CancellationToken cancellationToken = default);

    /// <summary>
    /// What became of the money paid for visits that were cancelled (ADR 0173), of the same cards and months as the past
    /// visits and with those still ahead. Null when the session no longer stands.
    /// </summary>
    Task<IReadOnlyList<CancelledVisitMoney>?> GetCancelledVisitMoneyAsync(Guid clientId, Instant signedInAt, CancellationToken cancellationToken = default);

    /// <summary>
    /// The client a session hangs on, for the booking's last step (ADR 0102). Null when the session no longer stands:
    /// the card is gone, erased, merged away or has no number, the number was changed after
    /// <paramref name="signedInAt"/>, or the client signed out after it (on any device).
    /// </summary>
    Task<ClientPortalClient?> FindClientAsync(Guid clientId, Instant signedInAt, CancellationToken cancellationToken = default);

    /// <summary>
    /// Ends every sign-in of the card that began before now (ADR 0102): the cookie on this device is the caller's to
    /// remove, a copy of it anywhere else stops opening anything, and so does every personal link of the card (ADR 0113),
    /// wherever it was left. Nothing happens for a card that does not exist here.
    /// </summary>
    Task SignOutEverywhereAsync(Guid clientId, CancellationToken cancellationToken = default);
}

/// <summary>Who is signed in, as the booking's last step shows them. The page masks the number.</summary>
/// <param name="MarketingConsent">Whether the card already carries the consent, so the tick is not asked again.</param>
public sealed record ClientPortalClient(Guid Id, string FirstName, string LastName, string PhoneE164, string? Email, bool MarketingConsent)
{
    /// <summary>Keeps the name, phone and email out of any log line that prints the record.</summary>
    public override string ToString() => $"{nameof(ClientPortalClient)} {{ Id = {Id} }}";
}

/// <param name="PhoneE164">The number that was typed; the page masks it.</param>
public sealed record ClientPortalPendingCode(Guid Id, string PhoneE164)
{
    /// <summary>Keeps the phone out of any log line that prints the record.</summary>
    public override string ToString() => $"{nameof(ClientPortalPendingCode)} {{ Id = {Id} }}";
}

public enum ClientPortalSignInOutcome
{
    SignedIn = 1,

    /// <summary>Wrong, expired, used up, spent, or the number has no card: one answer for all of them.</summary>
    Refused = 2,

    /// <summary>The id is not a sign-in of this salon.</summary>
    NotFound = 3,
}

/// <param name="ClientId">The card the session hangs on; set only when signed in.</param>
public sealed record ClientPortalSignIn(ClientPortalSignInOutcome Outcome, Guid? ClientId = null);

/// <summary>
/// What a client may see about a visit ahead of them: what, with whom and when. No price, no note, no name of
/// anybody else.
/// </summary>
/// <param name="PublicToken">The secret of the client's own change and cancel pages (ADR 0014); null on a visit booked at the desk before ADR 0029.</param>
public sealed record ClientPortalVisit(Guid AppointmentId, string ServiceName, string StaffName, Instant Start, Instant End, string? PublicToken);

/// <summary>
/// A visit that has begun, as its client may see it (ADR 0113): what, with whom, when and how it ended. No price, no
/// note, no name of anybody else.
/// </summary>
/// <param name="ServiceId">For "Book again"; null when the salon no longer offers the service.</param>
public sealed record ClientPortalPastVisit(Guid AppointmentId, string ServiceName, Guid? ServiceId, string StaffName, Instant Start, ClientPortalVisitState State);

/// <summary>How a past visit ended, in the words a client is shown.</summary>
public enum ClientPortalVisitState
{
    /// <summary>The salon has not said: still booked, confirmed or arrived. Nothing is shown.</summary>
    Unrecorded = 0,

    Done = 1,

    Cancelled = 2,

    /// <summary>The client did not come.</summary>
    Missed = 3,
}