using NodaTime;
using Salon.Core.Cqrs;
using Salon.Core.Domain;
using Salon.Core.Settings;

namespace Salon.Web.Framework.Booking.Details;

/// <summary>
/// What the details page shows above the form (ADR 0014): the chosen service, person ("anyone" when null) and start, in
/// the salon's zone. For a visit of several services (ADR 0095) the further ones are named too: the summary then names
/// them all and adds up their durations, prices and deposits. Null when a service is unknown or inactive, or the person
/// is not bookable here or does not offer one of them. A query.
/// </summary>
public sealed record BookingSummaryQuery(Guid ServiceId, Guid? StaffMemberId, Instant Start, IReadOnlyList<Guid>? ExtraServiceIds = null, IReadOnlyList<Guid?>? ExtraStaffIds = null) : IQuery<BookingSummary?>
{
    /// <summary>
    /// The client the booking will be made for, once they have proven who they are: the deposit is then their own (ADR 0170).
    /// Null for anybody else. Never what somebody typed: the page would tell them how the salon treats that client.
    /// </summary>
    public Guid? ClientId { get; init; }
}

/// <param name="StaffName">Null for "anyone available".</param>
/// <param name="RequireSmsVerification">Decides the wording of the submit button and the phone hint.</param>
/// <param name="Policy">The salon's cancellation policy (ADR 0022), shown before the client commits.</param>
/// <param name="Deposit">The deposit this service asks for at the price shown (ADR 0023); null when none. By the client's own rule when the query named them (ADR 0170).</param>
public sealed record BookingSummary(
    string ServiceName,
    Duration Duration,
    Money Price,
    bool PriceIsFrom,
    string? StaffName,
    Instant Start,
    DateTimeZone Zone,
    string SalonName,
    string ConsentWording,
    bool RequireSmsVerification,
    CancellationPolicySettings Policy,
    Money? Deposit = null)
{
    /// <summary>True when the code goes by email (ADR 0149): the hint is under the address, which is then required.</summary>
    public bool CodeByEmail { get; init; }

    /// <summary>True when a payment gateway takes the deposit by card straight after the booking (ADR 0082), instead of the salon asking for it later.</summary>
    public bool DepositPaidOnline { get; init; }

    /// <summary>The sentence that says the deposit before the client commits: how much, and how it will be paid.</summary>
    public string DepositTermsKey => (PriceIsFrom, DepositPaidOnline) switch
    {
        (false, false) => "Booking.Public.Deposit.Due",
        (true, false) => "Booking.Public.Deposit.DueFrom",
        (false, true) => "Booking.Public.Deposit.DueOnline",
        (true, true) => "Booking.Public.Deposit.DueFromOnline",
    };
}