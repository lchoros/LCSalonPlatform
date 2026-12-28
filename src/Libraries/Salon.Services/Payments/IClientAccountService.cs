using NodaTime;
using Salon.Core.Appointments;
using Salon.Core.Domain;
using Salon.Core.Payments;

namespace Salon.Services.Payments;

/// <summary>
/// A client's account with the salon (ADR 0022): the fee a missed or late-cancelled visit may carry, adding it, and
/// settling it by a payment taken at the salon or by a waiver. The cancellation policy only proposes; every line is added
/// by a person and names them. Lines are never changed or removed. Payments go through the salon's
/// <see cref="IPaymentProvider"/>, which in Phase 1 only records that the salon took the money itself. Called from a
/// command, everything shares the pipeline's transaction (ADR 0003).
/// </summary>
public interface IClientAccountService
{
    /// <summary>
    /// The visit, the fee the policy allows for it now and the fee already on the account, if any. Null when the salon has
    /// no such appointment.
    /// </summary>
    Task<AppointmentFee?> GetFeeAsync(Guid appointmentId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Adds the fee the policy proposes for the visit to the client's account. <paramref name="amount"/> null takes the
    /// proposed amount; a different one must be above zero and no more than the booked price. Throws
    /// <see cref="ClientAccountException"/> when the visit is unknown, carries no fee under the policy, already has one, or
    /// the amount is out of range.
    /// </summary>
    Task<FeeLine> ChargeFeeAsync(Guid appointmentId, decimal? amount, Guid? byUserId, CancellationToken cancellationToken = default);

    /// <summary>Lets the visit's fee go, in full, with the reason. Throws <see cref="ClientAccountException"/> when there is no open fee or no reason.</summary>
    Task<FeeLine> WaiveFeeAsync(Guid appointmentId, string? reason, Guid? byUserId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Records that the client paid the visit's fee, in full, at the salon. Throws <see cref="ClientAccountException"/> when
    /// there is no open fee or the payment plugin refuses to record it.
    /// </summary>
    Task<FeeLine> RecordFeePaymentAsync(Guid appointmentId, PaymentChoice method, Guid? byUserId, CancellationToken cancellationToken = default);

    /// <summary>
    /// The visit, the deposit it asks for and the deposit received for it, if any (ADR 0023). Null when the salon has no
    /// such appointment.
    /// </summary>
    Task<VisitDeposit?> GetDepositAsync(Guid appointmentId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Records that the salon received a deposit for the visit. <paramref name="amount"/> null takes the amount the
    /// booking asks for; a different one must be above zero, and both are at most what is left to pay for the
    /// visit (ADR 0165). Throws <see cref="ClientAccountException"/> when the visit is unknown or no longer active,
    /// already has a deposit or has nothing left to pay, the amount is out of range (or nothing was asked for and none
    /// was given), or the payment plugin refuses.
    /// </summary>
    Task<DepositLine> RecordDepositAsync(Guid appointmentId, decimal? amount, PaymentChoice method, Guid? byUserId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Records a deposit that a payment gateway took online (ADR 0082) as held, by
    /// <see cref="PaymentMethod.OnlineCard"/>, naming the gateway and its reference. Nothing is charged here and the
    /// salon's <see cref="IPaymentProvider"/> is not involved: the gateway already has the money. The same reference
    /// any number of times is one line, and two requests at once write one. Only exactly the amount the booking asks
    /// for is recorded (<see cref="OnlineDepositRules"/>); a visit that was cancelled meanwhile still gets its line,
    /// because the salon does hold the money and has to be able to give it back. Never throws for a refusal: the
    /// outcome says what happened.
    /// </summary>
    Task<OnlineDepositOutcome> RecordOnlineDepositAsync(OnlineDepositPayment payment, CancellationToken cancellationToken = default);

    /// <summary>
    /// Records that the visit's deposit went back to the client, in full. Throws <see cref="ClientAccountException"/>
    /// when there is none to return, or when it paid for the visit (<see cref="DepositLine.IsUsed"/>, ADR 0156).
    /// </summary>
    Task<DepositLine> ReturnDepositAsync(Guid appointmentId, PaymentChoice method, Guid? byUserId, CancellationToken cancellationToken = default);

    /// <summary>
    /// The bill of a visit (ADR 0024): the booked price, the deposit the salon holds for it, what is left to pay, the
    /// payment once taken, and the client's open fees from earlier visits, which can be paid on the same bill. Null when
    /// the salon has no such appointment.
    /// </summary>
    Task<VisitBill?> GetBillAsync(Guid appointmentId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Records that the client paid the bill with one method: what is left of the visit, and each open fee named in
    /// <paramref name="feeAppointmentIds"/> (by the visit the fee is about; unknown ids are ignored). Throws
    /// <see cref="ClientAccountException"/> when the visit is unknown, has not reached the chair (only an arrived or
    /// completed visit is paid for), there is nothing to pay, or the payment plugin refuses. The caller completes the
    /// visit; this only records money.
    /// </summary>
    Task<VisitBill> PayBillAsync(Guid appointmentId, PaymentChoice method, IReadOnlyCollection<Guid> feeAppointmentIds, Guid? byUserId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Records a part of the visit's price paid one way, before the rest is paid another (ADR 0061): "£20 in cash and
    /// the rest by card". The amount is above zero and less than what is left to pay for the visit; the visit stays
    /// open and <see cref="PayBillAsync"/> takes the rest. Any number of parts, each by its own method. The same form
    /// sent twice (<paramref name="partId"/>) is one part. Two requests at once cannot take more than the visit
    /// costs. Throws <see cref="ClientAccountException"/> when the visit is unknown, is not at the chair, is already
    /// paid, the amount is not a part, the method is not one the salon takes, or the payment plugin refuses.
    /// </summary>
    Task<VisitBill> PayPartAsync(Guid appointmentId, decimal amount, PaymentChoice method, Guid? byUserId, Guid? partId = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Records that the salon gave the client money back for a visit that was paid, all or part of it (ADR 0168): the
    /// salon hands it back itself, nothing is sent anywhere. Any number of times, together never more than was
    /// paid (<see cref="VisitRefundRules"/>). The bill stays paid and the visit keeps its status. The same form sent twice
    /// (<paramref name="refundId"/>) is one refund. Throws <see cref="ClientAccountException"/> when the visit is
    /// unknown, there is nothing to give back, the amount is out of range, the reason is missing, the method is not
    /// one the salon takes, or the payment plugin refuses.
    /// </summary>
    Task<VisitBill> RefundVisitAsync(Guid appointmentId, decimal amount, PaymentChoice method, string? reason, Guid? byUserId, Guid? refundId = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Puts a product on the visit's bill (ADR 0037), at the product's price of this moment. A product that already has
    /// an unpaid line on the bill gets its quantity raised instead of a second line. Nothing is paid and no stock moves
    /// until the bill is paid. Throws <see cref="ClientAccountException"/> when the visit is unknown or has not reached
    /// the chair, the product is not one the salon sells, or the quantity is out of range.
    /// </summary>
    Task<VisitBill> AddProductAsync(Guid appointmentId, Guid productId, int quantity, Guid? byUserId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Takes an unpaid product line off the visit's bill. Throws <see cref="ClientAccountException"/> when the visit or
    /// the line is unknown, or the line is already paid: money that was taken is not undone by editing a bill.
    /// </summary>
    Task<VisitBill> RemoveProductAsync(Guid appointmentId, Guid lineId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Records that the client brought back <paramref name="quantity"/> units of a paid product line and was given the
    /// money for them with <paramref name="method"/> (ADR 0040). The money goes on the account as its own line that
    /// points at the sale; the units go back on the shelf only when <paramref name="backOnShelf"/> says they can be
    /// sold again. Throws <see cref="ClientAccountException"/> when the visit or the line is unknown, the line was
    /// not paid, the quantity is more than the client still has, or the payment plugin refuses.
    /// </summary>
    Task<VisitBill> ReturnProductAsync(Guid appointmentId, Guid lineId, int quantity, PaymentChoice method, bool backOnShelf, Guid? byUserId, CancellationToken cancellationToken = default);


    /// <summary>What the client owes, every fee and every deposit on their account, newest first. Empty for a client without any or an unknown id.</summary>
    Task<ClientAccount> GetAccountAsync(Guid clientId, CancellationToken cancellationToken = default);

    /// <summary>
    /// The products the client bought and paid for (ADR 0037, ADR 0039), newest first, at most
    /// <see cref="PurchaseLine.MaxShown"/>. Empty for a client without any or an unknown id.
    /// </summary>
    Task<IReadOnlyList<PurchaseLine>> GetPurchasesAsync(Guid clientId, CancellationToken cancellationToken = default);
}

/// <param name="Start">In the salon's zone.</param>
/// <param name="Proposal">What the policy allows for this visit now, in full; null when it sets no fee or one is already on the account.</param>
/// <param name="DepositHeld">A deposit received for this visit and not returned (ADR 0023): the salon keeps it, so it counts toward the fee.</param>
/// <param name="Fee">The fee on the account, with how it was settled; null when none was added.</param>
public sealed record AppointmentFee(
    Guid AppointmentId,
    Guid ClientId,
    string ClientName,
    string ServiceName,
    string StaffName,
    ZonedDateTime Start,
    AppointmentStatus Status,
    Money Price,
    FeeProposal? Proposal,
    FeeLine? Fee,
    Money? DepositHeld = null)
{
    /// <summary>For a visit that did not take place: what was paid for it and can still go back on its bill (ADR 0168); null when nothing.</summary>
    public Money? GiveBack { get; init; }

    /// <summary>What is left of the proposed fee once the deposit held is taken off; null when nothing is proposed or the deposit covers it.</summary>
    public Money? Chargeable
    {
        get
        {
            if (Proposal is null)
            {
                return null;
            }

            var left = Proposal.Amount.Amount - (DepositHeld?.Amount ?? 0m);
            return left > 0m ? Proposal.Amount with { Amount = left } : null;
        }
    }

    /// <summary>The most a fee for this visit may be: the price less the deposit the salon already holds.</summary>
    public decimal MaxFee => Math.Max(0m, Price.Amount - (DepositHeld?.Amount ?? 0m));
}

/// <summary>A visit and its deposit (ADR 0023).</summary>
/// <param name="Start">In the salon's zone.</param>
/// <param name="Due">The deposit the booking asks for; null when it asks for none.</param>
/// <param name="Deposit">The deposit received, with its return if it went back; null when none was recorded.</param>
public sealed record VisitDeposit(
    Guid AppointmentId,
    Guid ClientId,
    string ClientName,
    string ServiceName,
    string StaffName,
    ZonedDateTime Start,
    AppointmentStatus Status,
    Money Price,
    Money? Due,
    DepositLine? Deposit)
{
    /// <summary>What is left to pay for the visit itself after its payments, parts and gift vouchers, and the deposit held.</summary>
    public required Money Left { get; init; }

    /// <summary>What was paid for this visit and can still go back on its bill (ADR 0168); null when there is nothing.</summary>
    public Money? GiveBack { get; init; }

    /// <summary>The deposit to propose at the desk: what the booking asks for, but no more than is left; null when there is none.</summary>
    public Money? Suggested => Due is { } due && Left.Amount > 0m ? due with { Amount = Math.Min(due.Amount, Left.Amount) } : null;

    public bool IsActive => AppointmentStateMachine.IsActive(Status);

    /// <summary>Whether the desk can record a deposit now.</summary>
    public bool CanRecord => Deposit is null && IsActive && Left.Amount > 0m;
}

/// <summary>A deposit the salon received, with its visit and, if it went back, the return.</summary>
/// <param name="AppointmentStart">In the salon's zone.</param>
public sealed record DepositLine(
    Guid EntryId,
    Guid AppointmentId,
    Money Amount,
    Instant At,
    string? ByName,
    PaymentMethod? Method,
    string? ProviderReference,
    string ServiceName,
    ZonedDateTime AppointmentStart,
    DepositReturn? Return)
{
    /// <summary>True while the salon still has the money.</summary>
    public bool IsHeld => Return is null;

    /// <summary>True when the visit's bill is settled and it took this deposit to settle it (ADR 0156): the money is the visit's price now.</summary>
    public bool IsUsed { get; init; }

    /// <summary>True while the money can go back to the client: held, and not what paid for the visit.</summary>
    public bool CanReturn => IsHeld && !IsUsed;

    /// <summary>Which of the salon's own methods it came by, with its name on that day (ADR 0060); null for a built-in one.</summary>
    public Guid? CustomMethodId { get; init; }

    public string? MethodName { get; init; }

    /// <summary>How it came, as a form offers it: a deposit goes back the same way unless the desk says otherwise.</summary>
    public PaymentChoice? PaidWith => Method is { } method ? new PaymentChoice(method, CustomMethodId) : null;
}

public sealed record DepositReturn(Instant At, string? ByName, PaymentMethod? Method, string? ProviderReference)
{
    /// <summary>The name of the salon's own method on the day of the return (ADR 0060); null for a built-in one.</summary>
    public string? MethodName { get; init; }
}

/// <summary>A visit as the checkout sees it (ADR 0024).</summary>
/// <param name="Start">In the salon's zone.</param>
/// <param name="DepositHeld">A deposit received for this visit and not returned: it comes off the bill.</param>
/// <param name="Payment">The payment taken for the visit; null while it is unpaid or the deposit covered it.</param>
/// <param name="OpenFees">The client's unsettled fees from other visits, oldest debt last.</param>
/// <param name="Products">The products on this bill in the order they were rung up, paid or not (ADR 0037).</param>
public sealed record VisitBill(
    Guid AppointmentId,
    Guid ClientId,
    string ClientName,
    string ServiceName,
    string StaffName,
    ZonedDateTime Start,
    AppointmentStatus Status,
    Money Price,
    Money? DepositHeld,
    VisitPaymentLine? Payment,
    IReadOnlyList<FeeLine> OpenFees,
    IReadOnlyList<BillProductLine> Products)
{
    /// <summary>Only a visit the client turned up for is paid for.</summary>
    public bool CanPay => Status is AppointmentStatus.Arrived or AppointmentStatus.Completed;

    /// <summary>What is left to pay for the visit itself: nothing once it is paid, else the price less the deposit held.</summary>
    public Money Outstanding => Price with { Amount = Payment is null ? TillRules.Outstanding(Price.Amount, (DepositHeld?.Amount ?? 0m) + (VoucherApplied?.Amount ?? 0m) + (PartPaid?.Amount ?? 0m)) : 0m };

    /// <summary>
    /// The parts of the visit's price already paid another way (ADR 0061), oldest first. Each counts like a deposit
    /// the salon holds: the visit has that much less left to pay.
    /// </summary>
    public IReadOnlyList<VisitPaymentLine> PartPayments { get; init; } = Array.Empty<VisitPaymentLine>();

    /// <summary>The part payments added up; null when there is none.</summary>
    public Money? PartPaid => PartPayments.Count > 0 ? Price with { Amount = PartPayments.Sum(p => p.Amount.Amount) } : null;

    /// <summary>The money given back for this visit (ADR 0168), oldest first. It changes nothing about what is left to pay.</summary>
    public IReadOnlyList<VisitRefundLine> Refunds { get; init; } = Array.Empty<VisitRefundLine>();

    /// <summary>The most that can still be given back for the visit itself; null when there is nothing (ADR 0168).</summary>
    public Money? GiveBack { get; init; }

    /// <summary>True while the deposit goes back as a deposit, on its own page (ADR 0156): it is not part of <see cref="GiveBack"/>.</summary>
    public bool DepositCanReturn { get; init; }

    /// <summary>What is left to pay for products: the lines nobody has paid for yet.</summary>
    public Money ProductsOutstanding => Price with { Amount = ProductSaleRules.Outstanding(Products.Select(p => (p.Quantity, p.UnitPrice.Amount, p.IsPaid))) };

    /// <summary>The visit and the products together, before any fee from an earlier visit.</summary>
    public Money ToPay => Price with { Amount = Outstanding.Amount + ProductsOutstanding.Amount };

    /// <summary>The client's open fees from earlier visits, added up.</summary>
    public Money OpenFeesTotal => Price with { Amount = OpenFees.Sum(f => f.Amount.Amount) };

    /// <summary>The most this bill can come to: the visit, the products and every open fee.</summary>
    public Money ToPayWithFees => Price with { Amount = ToPay.Amount + OpenFeesTotal.Amount };

    /// <summary>True while there is something a payment could settle: the visit, a product or an open fee.</summary>
    public bool HasSomethingToPay => ToPay.Amount > 0m || OpenFees.Count > 0;

    /// <summary>
    /// Gift vouchers used toward this visit (ADR 0057), added up; null when none. It counts like a deposit the salon
    /// holds: the visit has that much less left to pay.
    /// </summary>
    public Money? VoucherApplied { get; init; }

    /// <summary>The service of the visit, for booking the next one like it (ADR 0039).</summary>
    public Guid ServiceId { get; init; }

    /// <summary>Who the visit was with, for booking the next one with the same person.</summary>
    public Guid StaffMemberId { get; init; }
}

/// <summary>A product on a visit's bill (ADR 0037), with the name and the price it had when it was rung up.</summary>
/// <param name="PaidWith">How it was paid; null while it is unpaid.</param>
/// <param name="Returned">Units the client brought back and was given the money for (ADR 0040).</param>
public sealed record BillProductLine(Guid LineId, Guid ProductId, string Name, int Quantity, Money UnitPrice, PaymentMethod? PaidWith, bool IsPaid, int Returned = 0)
{
    public Money Total => UnitPrice with { Amount = ProductSaleRules.LineTotal(Quantity, UnitPrice.Amount) };

    /// <summary>Units the client still has; a paid line with some left can still be returned.</summary>
    public int Kept => Quantity - Returned;

    /// <summary>Which of the salon's own methods paid for it, with its name on that day (ADR 0060); null for a built-in one.</summary>
    public Guid? PaidWithCustomMethodId { get; init; }

    public string? PaidWithName { get; init; }

    /// <summary>How it was paid, as a form offers it: the money for a return goes back the same way unless the desk says otherwise.</summary>
    public PaymentChoice? PaidBy => PaidWith is { } method ? new PaymentChoice(method, PaidWithCustomMethodId) : null;
}

/// <summary>The payment taken for a visit at the checkout.</summary>
public sealed record VisitPaymentLine(
    Guid EntryId,
    Guid AppointmentId,
    Money Amount,
    Instant At,
    string? ByName,
    PaymentMethod? Method,
    string? ProviderReference)
{
    /// <summary>The name of the salon's own method on the day of the payment (ADR 0060); null for a built-in one.</summary>
    public string? MethodName { get; init; }

    /// <summary>True for a part paid before the rest (ADR 0061); false for the payment that settled the visit.</summary>
    public bool IsPart { get; init; }
}

/// <summary>Money the salon gave back for a visit that was paid (ADR 0168).</summary>
/// <param name="Reason">The words of whoever gave it back.</param>
public sealed record VisitRefundLine(Guid EntryId, Money Amount, Instant At, string? ByName, PaymentMethod? Method, string Reason)
{
    /// <summary>The name of the salon's own method on the day it went back (ADR 0060); null for a built-in one.</summary>
    public string? MethodName { get; init; }
}

public enum FeeStatus
{
    Owed = 0,
    Paid = 1,
    Waived = 2,
}

/// <summary>A fee with its visit and its settlement: one row of the account as people read it.</summary>
/// <param name="AppointmentStart">In the salon's zone.</param>
/// <param name="ByName">Display name of the login that added the fee; null when it is gone or unknown.</param>
public sealed record FeeLine(
    Guid EntryId,
    Guid AppointmentId,
    ClientAccountEntryKind Kind,
    Money Amount,
    Instant At,
    string? ByName,
    string ServiceName,
    ZonedDateTime AppointmentStart,
    FeeSettlement? Settlement)
{
    public FeeStatus Status => Settlement switch
    {
        null => FeeStatus.Owed,
        { Kind: ClientAccountEntryKind.FeePayment } => FeeStatus.Paid,
        _ => FeeStatus.Waived,
    };
}

/// <param name="Kind"><see cref="ClientAccountEntryKind.FeePayment"/> or <see cref="ClientAccountEntryKind.FeeWaived"/>.</param>
/// <param name="Method">How it was paid; null for a waiver.</param>
/// <param name="Note">Why it was waived; null for a payment.</param>
/// <param name="ProviderReference">The payment plugin's reference; null for a waiver.</param>
public sealed record FeeSettlement(
    ClientAccountEntryKind Kind,
    Instant At,
    string? ByName,
    PaymentMethod? Method,
    string? Note,
    string? ProviderReference)
{
    /// <summary>The name of the salon's own method on the day of the payment (ADR 0060); null for a built-in one or a waiver.</summary>
    public string? MethodName { get; init; }
}

/// <param name="Owed">The open fees added up; null when the client owes nothing.</param>
/// <param name="Deposits">Every deposit received from the client, newest first, returned ones included.</param>
public sealed record ClientAccount(Money? Owed, IReadOnlyList<FeeLine> Fees, IReadOnlyList<DepositLine> Deposits)
{
    public static ClientAccount Empty { get; } = new(null, [], []);
}

/// <summary>A product the client paid for on the bill of a visit: one row of "Products bought" on their card.</summary>
/// <param name="PaidAt">In the salon's zone.</param>
public sealed record PurchaseLine(Guid AppointmentId, string ProductName, int Quantity, Money Total, ZonedDateTime PaidAt, PaymentMethod? Method)
{
    /// <summary>The card shows the latest purchases, not a ledger; the till and the reports have the rest.</summary>
    public const int MaxShown = 20;

    /// <summary>The name of the salon's own method on the day of the payment (ADR 0060); null for a built-in one.</summary>
    public string? MethodName { get; init; }
}

public enum ClientAccountRefusal
{
    /// <summary>The salon has no such appointment.</summary>
    NotFound = 1,

    /// <summary>The policy sets no fee for this visit (it took place, was cancelled in time, or the percentage is zero).</summary>
    NoFeeUnderPolicy = 2,

    /// <summary>The visit already has a fee on the account.</summary>
    AlreadyCharged = 3,

    /// <summary>The amount is not above zero or is more than the booked price.</summary>
    AmountOutOfRange = 4,

    /// <summary>The visit has no fee to settle.</summary>
    NoFee = 5,

    /// <summary>The fee has already been paid or waived.</summary>
    AlreadySettled = 6,

    /// <summary>A waiver needs a reason.</summary>
    ReasonRequired = 7,

    /// <summary>The payment plugin did not record the payment.</summary>
    PaymentNotRecorded = 8,

    /// <summary>The deposit the salon holds for the visit already covers the fee the policy allows.</summary>
    CoveredByDeposit = 9,

    /// <summary>The visit already has a deposit.</summary>
    DepositAlreadyRecorded = 10,

    /// <summary>A deposit is taken for a visit that is still on; this one is finished or cancelled.</summary>
    VisitNotActive = 11,

    /// <summary>The visit has no deposit to return, or it already went back.</summary>
    NoDepositHeld = 12,

    /// <summary>Only a visit the client turned up for (arrived or completed) is paid for at the checkout.</summary>
    VisitNotPayable = 13,

    /// <summary>The visit is already paid (or covered by its deposit) and no open fee was chosen.</summary>
    NothingToPay = 14,

    /// <summary>The product is unknown to the salon, no longer used or has no price: it is not one the salon sells (ADR 0037).</summary>
    ProductNotForSale = 15,

    /// <summary>A bill line holds between one and <see cref="ProductSaleRules.MaxQuantity"/> units.</summary>
    QuantityOutOfRange = 16,

    /// <summary>The product line is already paid; a paid line stays on the bill.</summary>
    ProductLinePaid = 17,

    /// <summary>The shelf of a product on the bill kept changing while the bill was paid; nothing was recorded.</summary>
    StockNotRecorded = 18,

    /// <summary>Only a product that was paid for can be returned; an unpaid one is simply taken off the bill.</summary>
    ProductLineNotPaid = 19,

    /// <summary>More units were to be returned than the client still has of that line.</summary>
    ReturnMoreThanKept = 20,

    /// <summary>The method chosen is not one the salon takes: not known, or one of its own taken out of use (ADR 0060).</summary>
    MethodNotOffered = 21,

    /// <summary>A part payment is above zero and less than what is left to pay for the visit (ADR 0061).</summary>
    PartNotLessThanDue = 22,

    /// <summary>The same form is being recorded by another request at this moment, or its id is another line's.</summary>
    AlreadyBeingRecorded = 23,

    /// <summary>The deposit came off a bill that is settled: it paid for the visit, so there is nothing to give back (ADR 0156).</summary>
    DepositUsedOnPaidBill = 24,

    /// <summary>The visit is not paid yet, or everything that was paid for it has gone back already (ADR 0168).</summary>
    NothingToGiveBack = 25,

    /// <summary>The amount to give back is not above zero, or is more than can still go back for the visit (ADR 0168).</summary>
    RefundOutOfRange = 26,

    /// <summary>Money given back for a visit needs a reason (ADR 0168).</summary>
    RefundReasonRequired = 27,
}

/// <summary>A request the account refuses; <see cref="Refusal"/> says why, for the message the screen shows.</summary>
public sealed class ClientAccountException : Exception
{
    public ClientAccountException()
        : this(ClientAccountRefusal.NotFound)
    {
    }

    public ClientAccountException(string message)
        : base(message)
    {
    }

    public ClientAccountException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public ClientAccountException(ClientAccountRefusal refusal, Exception? innerException = null)
        : base($"The client account refused the request: {refusal}.", innerException)
    {
        Refusal = refusal;
    }

    public ClientAccountRefusal Refusal { get; } = ClientAccountRefusal.NotFound;
}