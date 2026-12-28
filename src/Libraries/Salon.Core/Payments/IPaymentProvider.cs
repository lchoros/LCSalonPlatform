using Salon.Core.Domain;
using Salon.Core.Plugins;

namespace Salon.Core.Payments;

/// <summary>
/// Payment plugin contract. Phase 1 ships only <c>ManualPaymentProvider</c>, which records money taken at the salon's own
/// terminal or in cash and never charges anything. Stripe Connect drops in at M3 behind the same contract.
/// </summary>
public interface IPaymentProvider : IPlugin
{
    /// <summary>True only for gateways that can charge a card online. Manual is always false.</summary>
    bool SupportsOnlineCharge { get; }

    Task<PaymentResult> RecordDepositAsync(PaymentRequest request, CancellationToken cancellationToken = default);

    /// <summary>Records that a deposit went back to the client (ADR 0023). A gateway refunds here; Manual only records.</summary>
    Task<PaymentResult> RecordDepositReturnAsync(PaymentRequest request, CancellationToken cancellationToken = default);

    Task<PaymentResult> RecordInSalonPaymentAsync(PaymentRequest request, CancellationToken cancellationToken = default);

    Task<PaymentResult> RecordNoShowFeeAsync(PaymentRequest request, CancellationToken cancellationToken = default);

    /// <summary>Records that money went back to a client for something they returned (ADR 0040) or a visit that was paid (ADR 0168). A gateway refunds here; Manual only records.</summary>
    Task<PaymentResult> RecordRefundAsync(PaymentRequest request, CancellationToken cancellationToken = default);
}

public enum PaymentMethod
{
    Cash = 0,
    CardAtSalonTerminal = 1,
    BankTransfer = 2,
    Voucher = 3,

    /// <summary>
    /// A method the salon named itself (ADR 0060): PayPal, a second card machine, a cheque. The line that carries it
    /// says which one (<see cref="ClientAccountEntry.CustomMethodId"/>).
    /// </summary>
    Other = 4,

    /// <summary>
    /// A card charged online on a payment gateway's own hosted page (ADR 0082: Stripe in test mode, the deposit of an
    /// online booking). Only a gateway writes it: it is never offered at the desk and never accepted from a form
    /// (<see cref="SalonPaymentMethodRules.IsGatewayOnly"/>). The line names the gateway
    /// (<see cref="ClientAccountEntry.ProviderSystemName"/>) and carries its reference.
    /// </summary>
    OnlineCard = 5,
}

public sealed record PaymentRequest(
    Guid TenantId,
    Guid? AppointmentId,
    Money Amount,
    PaymentMethod Method,
    string? Note = null);

public sealed record PaymentResult(bool Succeeded, string ProviderReference, string? Error = null)
{
    public static PaymentResult Success(string reference) => new(true, reference);

    public static PaymentResult Failure(string error) => new(false, string.Empty, error);
}