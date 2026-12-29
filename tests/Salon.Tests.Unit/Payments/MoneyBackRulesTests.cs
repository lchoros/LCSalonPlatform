using System.Globalization;
using NodaTime;
using Salon.Core.Appointments;
using Salon.Core.Domain;
using Salon.Core.Payments;
using Salon.Core.Settings;

namespace Salon.Tests.Unit.Payments;

/// <summary>Whose money a cancelled visit's deposit is, and how the free period is said (ADR 0173).</summary>
public class MoneyBackRulesTests
{
    private const AppointmentStatus Client = AppointmentStatus.CancelledByClient;
    private const AppointmentStatus Salon = AppointmentStatus.CancelledBySalon;

    [Theory]
    [InlineData(Client, false, 20, 0, false, false, MoneyBackState.Due)]
    [InlineData(Client, false, 5, 15, false, false, MoneyBackState.Due)]
    [InlineData(Client, true, 20, 0, false, false, MoneyBackState.SalonDecides)]
    [InlineData(Client, true, 20, 0, true, false, MoneyBackState.Asked)]
    [InlineData(Client, true, 20, 0, true, true, MoneyBackState.Kept)]
    [InlineData(Client, true, 0, 20, true, false, MoneyBackState.GivenBack)]
    [InlineData(Client, true, 0, 20, true, true, MoneyBackState.GivenBack)]
    [InlineData(Client, true, 0, 0, false, false, MoneyBackState.None)]
    [InlineData(Salon, false, 20, 0, false, false, MoneyBackState.Due)]
    [InlineData(Salon, true, 20, 0, false, false, MoneyBackState.SalonDecides)]
    [InlineData(AppointmentStatus.Booked, true, 20, 0, false, false, MoneyBackState.None)]
    [InlineData(AppointmentStatus.NoShow, true, 20, 0, false, false, MoneyBackState.None)]
    [InlineData(AppointmentStatus.Completed, true, 20, 0, false, false, MoneyBackState.None)]
    public void The_state_follows_from_the_visit_and_the_ledger(AppointmentStatus status, bool late, int held, int givenBack, bool asked, bool kept, MoneyBackState expected)
        => MoneyBackRules.State(status, late, held, givenBack, asked, kept).ShouldBe(expected);

    [Fact]
    public void A_gift_voucher_is_never_money_to_give_back()
        => MoneyBackRules.PaidKinds.Concat(MoneyBackRules.GivenBackKinds).ShouldNotContain(ClientAccountEntryKind.VoucherRedeemed);

    [Theory]
    [InlineData(0, 0, NoticeUnit.Hours)]
    [InlineData(1, 1, NoticeUnit.Hours)]
    [InlineData(24, 24, NoticeUnit.Hours)]
    [InlineData(48, 48, NoticeUnit.Hours)]
    [InlineData(72, 3, NoticeUnit.Days)]
    [InlineData(100, 100, NoticeUnit.Hours)]
    [InlineData(168, 7, NoticeUnit.Days)]
    [InlineData(336, 14, NoticeUnit.Days)]
    [InlineData(1440, 60, NoticeUnit.Days)]
    public void A_long_period_is_said_in_days_and_means_the_same_hours(int hours, int count, NoticeUnit unit)
    {
        var period = NoticePeriod.From(hours);
        period.ShouldBe(new NoticePeriod(count, unit));
        period.Hours.ShouldBe(hours);
    }

    [Fact]
    public void What_was_written_down_at_the_cancellation_wins_over_the_policy_of_today()
    {
        var start = Instant.FromUtc(2027, 3, 1, 10, 0);
        var cancelledAt = start - Duration.FromDays(5);
        var policy = new CancellationPolicySettings { FreeChangeHours = 14 * 24, LateCancellationFeePercent = 50m };

        CancellationPolicy.WasLate(false, start, cancelledAt, policy).ShouldBeFalse();
        CancellationPolicy.WasLate(true, start, start - Duration.FromDays(40), policy).ShouldBeTrue();
        CancellationPolicy.WasLate(null, start, cancelledAt, policy).ShouldBeTrue(string.Create(CultureInfo.InvariantCulture, $"cancelled before this was kept: {policy.FreeChangeHours} hours decide"));
        CancellationPolicy.Propose(Client, start, cancelledAt, new Money(20m, "GBP"), policy, cancelledLate: false).ShouldBeNull();
        CancellationPolicy.Propose(Client, start, cancelledAt, new Money(20m, "GBP"), policy).ShouldNotBeNull();
        CancellationPolicy.Propose(Salon, start, cancelledAt, new Money(20m, "GBP"), policy, cancelledLate: false).ShouldBeNull("the salon cancelled");
        CancellationPolicy.Propose(Salon, start, cancelledAt, new Money(20m, "GBP"), policy).ShouldNotBeNull("cancelled at the desk before it was asked who");
    }
}