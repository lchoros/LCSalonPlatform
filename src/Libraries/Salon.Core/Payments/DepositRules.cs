namespace Salon.Core.Payments;

/// <summary>
/// Which deposit (glossary: "Zadatek") a booking asks for (ADR 0023). Pure. The most specific rule wins: the client's own
/// percentage, else the service's, else the salon's default. Zero at any level means "no deposit" at that level, so a
/// trusted client can be exempted and a single service can opt out of the salon's rule.
/// </summary>
public static class DepositRules
{
    public const decimal MaxPercent = 100m;

    /// <summary>The percentage that applies, between 0 and <see cref="MaxPercent"/>.</summary>
    public static decimal Percent(decimal salonDefault, decimal? serviceOverride, decimal? clientOverride)
        => Math.Clamp(clientOverride ?? serviceOverride ?? salonDefault, 0m, MaxPercent);

    /// <summary>The deposit for a visit at <paramref name="price"/>: to the penny, halves up, never above the price; 0 means none.</summary>
    public static decimal Amount(decimal price, decimal percent) => CancellationPolicy.FeeAmount(price, percent);

    /// <summary>
    /// Whether a deposit held has paid for its visit (ADR 0156), so that giving it back would leave a settled bill
    /// short. The bill is settled by its final payment, or by the visit's end when nothing was left to pay. A deposit
    /// the bill did not need (it arrived after the visit was paid in full) has bought nothing and is not used.
    /// </summary>
    /// <param name="paidOtherwise">Everything else toward the visit's price: payments, parts and gift vouchers.</param>
    public static bool IsUsed(decimal price, decimal deposit, decimal paidOtherwise, bool hasFinalPayment, bool isCompleted)
        => paidOtherwise < price && (hasFinalPayment || (isCompleted && TillRules.Outstanding(price, deposit + paidOtherwise) == 0m));

    public static bool IsPercentInRange(decimal? percent) => percent is null or (>= 0m and <= MaxPercent);
}