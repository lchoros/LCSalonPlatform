using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;
using Salon.Core.Appointments;
using Salon.Core.Payments;

namespace Salon.Tests.Unit.Payments;

/// <summary>When money can be given back for a visit, and how much at most (ADR 0168).</summary>
public class VisitRefundRulesTests
{
    [Theory]
    [InlineData(AppointmentStatus.Completed, true, 0, true)]
    [InlineData(AppointmentStatus.Completed, false, 0, true)]
    [InlineData(AppointmentStatus.Completed, false, 5, false)]
    [InlineData(AppointmentStatus.Arrived, false, 0, false)]
    [InlineData(AppointmentStatus.Arrived, false, 12, false)]
    [InlineData(AppointmentStatus.Booked, false, 20, false)]
    [InlineData(AppointmentStatus.Confirmed, false, 0, false)]
    [InlineData(AppointmentStatus.CancelledByClient, false, 5, true)]
    [InlineData(AppointmentStatus.CancelledBySalon, false, 5, true)]
    [InlineData(AppointmentStatus.NoShow, false, 5, true)]
    public void Only_a_settled_visit_or_one_that_did_not_take_place_is_refunded(AppointmentStatus status, bool finalPayment, decimal outstanding, bool open)
        => VisitRefundRules.IsOpen(status, finalPayment, outstanding).ShouldBe(open);

    [Theory]
    [InlineData(20, 0, false, 0, 20)]
    [InlineData(15, 5, false, 0, 20)]
    [InlineData(20, 5, true, 0, 20)]
    [InlineData(20, 0, false, 12.5, 7.5)]
    [InlineData(20, 0, false, 20, 0)]
    [InlineData(0, 5, true, 0, 0)]
    public void The_most_is_the_visits_money_less_what_went_back_and_a_deposit_only_once(decimal paid, decimal deposit, bool depositCanReturn, decimal givenBack, decimal most)
        => VisitRefundRules.Most(paid, deposit, depositCanReturn, givenBack).ShouldBe(most);

    [Theory]
    [InlineData(0.01, true)]
    [InlineData(20, true)]
    [InlineData(20.01, false)]
    [InlineData(0, false)]
    [InlineData(-5, false)]
    [InlineData(7.555, false)]
    public void An_amount_is_above_zero_to_the_penny_and_at_most_what_is_left(decimal amount, bool valid)
        => VisitRefundRules.IsAmount(amount, 20m).ShouldBe(valid);

    [Property]
    public Property However_many_refunds_are_asked_for_what_goes_back_is_never_more_than_was_paid()
        => Prop.ForAll(
            Gen.Choose(0, 10_000).ListOf().ToArbitrary(),
            asked =>
            {
                const decimal paid = 60m;
                var back = 0m;
                foreach (var amount in asked.Select(pennies => pennies / 100m).Where(a => VisitRefundRules.IsAmount(a, VisitRefundRules.Most(paid, 0m, false, back))))
                {
                    back += amount;
                }

                return back <= paid;
            });
}