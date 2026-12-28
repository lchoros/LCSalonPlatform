using NodaTime;
using Salon.Core.Appointments;
using Salon.Core.Domain;
using Salon.Core.Payments;

namespace Salon.Services.Payments;

/// <summary>
/// What becomes of the money of a cancelled visit (ADR 0173): read from the visit and the ledger, with the client's
/// request and the salon's answer beside them. It moves no money: a deposit is returned and money is given back by
/// <see cref="IClientAccountService"/> only.
/// </summary>
public interface IMoneyBackService
{
    /// <summary>The money of the whole visit an appointment belongs to (ADR 0095). Whose visit it is, the caller has checked.</summary>
    Task<VisitMoney> GetForVisitAsync(Guid appointmentId, CancellationToken cancellationToken = default);

    /// <summary>The cancelled visits of these cards that began or were to begin after <paramref name="from"/> and had money paid for them, the latest first.</summary>
    Task<IReadOnlyList<CancelledVisitMoney>> ListForClientsAsync(IReadOnlyCollection<Guid> clientIds, Instant from, CancellationToken cancellationToken = default);

    /// <summary>
    /// The client asks for the money of a visit they cancelled late. True when a request was written; false when there is
    /// nothing to ask for: in time, not cancelled by the client, no money held, asked before or answered.
    /// </summary>
    Task<bool> AskAsync(Guid appointmentId, string? reason, CancellationToken cancellationToken = default);
}

/// <param name="Held">What the client has paid for the parts of the visit that still stand; null for nothing.</param>
/// <param name="OnlyDeposit">All of it is a deposit.</param>
/// <param name="Cancelled">The cancelled parts of the visit money was paid for.</param>
public sealed record VisitMoney(Money? Held, bool OnlyDeposit, IReadOnlyList<CancelledVisitMoney> Cancelled)
{
    /// <summary>Some of it was paid with a voucher, so nobody may read the amount as cash.</summary>
    public bool ByVoucher { get; init; }

    /// <summary>The client may still ask for some of it.</summary>
    public bool CanAsk => Cancelled.Any(c => c.State == MoneyBackState.SalonDecides);
}

/// <param name="State">Never <see cref="MoneyBackState.None"/>.</param>
/// <param name="Held">What the salon still has.</param>
/// <param name="GivenBack">What went back; zero for nothing.</param>
/// <param name="GivenBackAt">When the last of it went back.</param>
public sealed record CancelledVisitMoney(
    Guid AppointmentId,
    Guid ClientId,
    Guid ServiceId,
    string ServiceName,
    Instant Start,
    AppointmentStatus Status,
    Instant? CancelledAt,
    MoneyBackState State,
    Money Held,
    Money GivenBack,
    Instant? GivenBackAt)
{
    /// <summary>The secret of the client's own page; null for a visit without one.</summary>
    public string? PublicToken { get; init; }

    /// <summary>Some of the money was paid with a voucher, so nobody may read the amount as cash.</summary>
    public bool ByVoucher { get; init; }

    public Instant? AskedAt { get; init; }

    /// <summary>What the client wrote when they asked.</summary>
    public string? Reason { get; init; }

    /// <summary>What the salon wrote when it kept the money.</summary>
    public string? SalonNote { get; init; }

    /// <summary>Keeps the words of either side out of any log line that prints the record.</summary>
    public override string ToString() => $"{nameof(CancelledVisitMoney)} {{ AppointmentId = {AppointmentId}, State = {State} }}";
}