namespace Salon.Core.Payments;

/// <summary>
/// What decides a deposit besides the service: the salon's default and, when it is known who books, the client's own
/// percentage (ADR 0023, ADR 0170). The pages that say a deposit and the booking that asks for it both use this. Pure.
/// </summary>
/// <param name="ClientOwn">Null when the client has no rule of their own, or when nobody may know who is asking.</param>
public sealed record DepositTerms(decimal SalonDefault, decimal? ClientOwn)
{
    /// <summary>The deposit for one service at <paramref name="price"/>; 0 means none.</summary>
    public decimal Amount(decimal price, decimal? servicePercent)
        => DepositRules.Amount(price, DepositRules.Percent(SalonDefault, servicePercent, ClientOwn));

    /// <summary>The same salon for somebody unknown: what the pages show before a client has proven who they are.</summary>
    public DepositTerms ForAnybody => this with { ClientOwn = null };
}

/// <summary>How the deposit asked of a client compares with the one shown before it was known who they are.</summary>
public enum DepositChange
{
    None = 0,
    Lower = 1,
    Higher = 2,
}