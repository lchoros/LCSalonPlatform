using Salon.Core.Appointments;

namespace Salon.Core.Payments;

/// <summary>
/// Money given back to a client for a visit that was paid (ADR 0168). Pure. The visit's own money can go back: what was
/// paid at the checkout, the parts paid before it, and a deposit that is not returned as a deposit any more. A gift
/// voucher is not money taken for the visit (ADR 0057), and products have their own return (ADR 0040).
/// </summary>
public static class VisitRefundRules
{
    /// <summary>
    /// Whether money can be given back now: the bill is settled, or the visit did not take place. A visit still being
    /// paid is not refunded, so a refund never has to say whether the client owes that much again.
    /// </summary>
    /// <param name="outstanding">What is left to pay for the visit, refunds left out.</param>
    public static bool IsOpen(AppointmentStatus status, bool hasFinalPayment, decimal outstanding)
        => status == AppointmentStatus.NoShow
            || AppointmentStateMachine.IsCancelled(status)
            || hasFinalPayment
            || (status == AppointmentStatus.Completed && outstanding == 0m);

    /// <summary>The most that can still go back: the visit's money less what went back already, never below zero.</summary>
    /// <param name="paid">The payment at the checkout and the parts before it.</param>
    /// <param name="depositHeld">The deposit held, 0 for none.</param>
    /// <param name="depositCanReturn">True while the deposit goes back as a deposit (ADR 0156), so that it is not offered twice.</param>
    public static decimal Most(decimal paid, decimal depositHeld, bool depositCanReturn, decimal givenBack)
        => Math.Max(0m, paid + (depositCanReturn ? 0m : depositHeld) - givenBack);

    /// <summary>Above zero, to the penny, and no more than can still go back.</summary>
    public static bool IsAmount(decimal amount, decimal most) => amount > 0m && amount <= most && decimal.Round(amount, 2) == amount;
}