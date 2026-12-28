using NodaTime;
using Salon.Core.Domain;
using Salon.Core.Tenancy;

namespace Salon.Core.Payments;

/// <summary>
/// One line of a client's account with the salon (ADR 0022, ADR 0023): a fee the client owes or what settled it, a
/// deposit the salon received or gave back. Tenant-owned and
/// append-only: a line is never edited or deleted, a mistake is corrected by another line (a fee is waived, not removed),
/// so the list itself is the audit trail of who decided what and when. <see cref="Amount"/> is always positive; whether
/// it is owed or settles a debt follows from <see cref="Kind"/> (<see cref="ClientAccountRules"/>).
/// Nothing here charges anybody: a payment line records money the salon took itself (ADR 0022, Phase 1).
/// </summary>
public class ClientAccountEntry : BaseEntity, ITenantEntity
{
    public const int NoteMaxLength = 500;
    public const int CurrencyLength = 3;
    public const int ProviderNameMaxLength = 100;
    public const int ProviderReferenceMaxLength = 200;

    public Guid TenantId { get; set; }

    /// <summary>
    /// Whose account the line is on. Null only for a sale at the counter to somebody who is not a client of the salon
    /// (ADR 0053): money that came in and belongs to no card.
    /// </summary>
    public Guid? ClientId { get; set; }

    /// <summary>The visit the line is about; every fee and its settlement carry it.</summary>
    public Guid? AppointmentId { get; set; }

    public ClientAccountEntryKind Kind { get; set; }

    /// <summary>Always above zero; the direction is the kind's.</summary>
    public decimal Amount { get; set; }

    /// <summary>ISO 4217 code of <see cref="Amount"/>.</summary>
    public required string Currency { get; set; }

    /// <summary>How the money changed hands; on payment, deposit and return lines.</summary>
    public PaymentMethod? Method { get; set; }

    /// <summary>
    /// Which of the salon's own methods it was (ADR 0060); set exactly when <see cref="Method"/> is
    /// <see cref="PaymentMethod.Other"/>.
    /// </summary>
    public Guid? CustomMethodId { get; set; }

    /// <summary>
    /// What the salon called its own method on the day of the line, so the line reads the same after a rename; null
    /// for the built-in methods, whose names are the resources'.
    /// </summary>
    public string? MethodName { get; set; }

    /// <summary>System name of the payment plugin that recorded a payment line.</summary>
    public string? ProviderSystemName { get; set; }

    /// <summary>The plugin's reference for a payment line. Never card data.</summary>
    public string? ProviderReference { get; set; }

    /// <summary>The fee a waiver or payment settles, or the deposit a return gives back.</summary>
    public Guid? RelatedEntryId { get; set; }

    /// <summary>Why a fee was waived or money was given back for a visit; optional remark otherwise.</summary>
    public string? Note { get; set; }

    public Instant At { get; set; }

    /// <summary>The login that added the line.</summary>
    public Guid? ByUserId { get; set; }

    public Money Money => new(Amount, Currency);
}

public enum ClientAccountEntryKind
{
    /// <summary>The client did not turn up; they owe this.</summary>
    NoShowFee = 1,

    /// <summary>The visit was cancelled inside the notice period; they owe this.</summary>
    LateCancellationFee = 2,

    /// <summary>The salon let a fee go; settles it in full.</summary>
    FeeWaived = 3,

    /// <summary>The client paid a fee at the salon; settles it in full.</summary>
    FeePayment = 4,

    /// <summary>The salon received a deposit for a visit (ADR 0023).</summary>
    DepositPaid = 5,

    /// <summary>The salon gave a deposit back, in full.</summary>
    DepositReturned = 6,

    /// <summary>The client paid for a visit at the checkout (ADR 0024): the price less the deposit the salon held.</summary>
    VisitPayment = 7,

    /// <summary>The client paid for products on a visit's bill (ADR 0037): the lines of <see cref="VisitProductLine"/> this entry settles.</summary>
    ProductSale = 8,

    /// <summary>The salon gave money back for products a client returned (ADR 0040); points at the sale it undoes in part or in full.</summary>
    ProductReturn = 9,

    /// <summary>The salon sold a gift voucher (ADR 0057): money in today for a visit somebody will have later. No client.</summary>
    VoucherSale = 10,

    /// <summary>
    /// A gift voucher was used toward a visit (ADR 0057): no money changes hands, the visit has that much less left to
    /// pay. Points at the sale of the voucher.
    /// </summary>
    VoucherRedeemed = 11,

    /// <summary>The salon gave the money back for a gift voucher nobody had used (ADR 0057). No client; points at the sale.</summary>
    VoucherRefund = 12,

    /// <summary>
    /// A part of a visit's price paid one way before the rest is paid another (ADR 0061): money in, toward the visit,
    /// less than what was left. The payment that settles the visit is still one <see cref="VisitPayment"/>.
    /// </summary>
    PartPayment = 13,

    /// <summary>
    /// A line recorded under the wrong method was put right (ADR 0064): this much came in by the method named here.
    /// With its twin <see cref="MethodCorrectionOut"/> it moves the money of one line from one method to another and
    /// changes nothing else. Points at the line it corrects.
    /// </summary>
    MethodCorrectionIn = 14,

    /// <summary>The other half of a correction (ADR 0064): this much went out by the method named here. Points at the line it corrects.</summary>
    MethodCorrectionOut = 15,

    /// <summary>
    /// The salon gave money back to a client for a visit that was paid, all or part of it (ADR 0168). The reason is in
    /// <see cref="ClientAccountEntry.Note"/>. The bill stays paid: the client does not owe it again.
    /// </summary>
    VisitRefund = 16,
}