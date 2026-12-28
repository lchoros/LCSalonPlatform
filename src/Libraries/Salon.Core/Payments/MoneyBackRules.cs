using Salon.Core.Appointments;

namespace Salon.Core.Payments;

/// <summary>What becomes of the money a client paid for a visit that was then cancelled (ADR 0173).</summary>
public enum MoneyBackState
{
    /// <summary>The visit is not cancelled, or no money was paid for it.</summary>
    None = 0,

    /// <summary>All of it goes back: the client cancelled in time, or the salon cancelled.</summary>
    Due = 1,

    /// <summary>The client cancelled late and has not asked: the salon decides.</summary>
    SalonDecides = 2,

    /// <summary>The client cancelled late and asked; the salon has not answered.</summary>
    Asked = 3,

    /// <summary>The salon decided to keep it.</summary>
    Kept = 4,

    /// <summary>All of it has gone back.</summary>
    GivenBack = 5,
}

/// <summary>
/// The rules of money after a cancellation (ADR 0173). Pure. The amounts come from the ledger, so a visit leaves the
/// salon's list by itself when the last of its money has gone back.
/// </summary>
public static class MoneyBackRules
{
    /// <summary>Money the client paid for the visit. Not a gift voucher, which is not cash (ADR 0057), and not products or fees.</summary>
    public static IReadOnlyList<ClientAccountEntryKind> PaidKinds { get; } =
        [ClientAccountEntryKind.DepositPaid, ClientAccountEntryKind.PartPayment, ClientAccountEntryKind.VisitPayment];

    /// <summary>Money that went back to the client for the visit.</summary>
    public static IReadOnlyList<ClientAccountEntryKind> GivenBackKinds { get; } =
        [ClientAccountEntryKind.DepositReturned, ClientAccountEntryKind.VisitRefund];

    /// <param name="wasLate">Whether the client was inside the notice period when they cancelled. The salon's own cancellation is never late.</param>
    /// <param name="held">What was paid less what went back.</param>
    public static MoneyBackState State(AppointmentStatus status, bool wasLate, decimal held, decimal givenBack, bool asked, bool kept)
    {
        if (!AppointmentStateMachine.IsCancelled(status))
        {
            return MoneyBackState.None;
        }

        if (held <= 0m)
        {
            return givenBack > 0m ? MoneyBackState.GivenBack : MoneyBackState.None;
        }

        if (status == AppointmentStatus.CancelledBySalon || !wasLate)
        {
            return MoneyBackState.Due;
        }

        return kept ? MoneyBackState.Kept : asked ? MoneyBackState.Asked : MoneyBackState.SalonDecides;
    }
}