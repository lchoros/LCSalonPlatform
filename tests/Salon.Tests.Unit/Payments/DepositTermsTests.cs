using Salon.Core.Payments;

namespace Salon.Tests.Unit.Payments;

/// <summary>One rule for the page that says a deposit and the booking that asks for it (ADR 0170).</summary>
public class DepositTermsTests
{
    [Theory]
    [InlineData(100, 50, 40)]
    [InlineData(0, 50, 0)]
    [InlineData(null, 50, 20)]
    [InlineData(null, null, 10)]
    public void The_clients_own_rule_comes_first_then_the_services_then_the_salons(int? own, int? service, int expected)
        => new DepositTerms(25m, own).Amount(40m, service).ShouldBe(expected);

    [Fact]
    public void Terms_for_anybody_carry_nothing_of_the_client()
        => new DepositTerms(25m, 100m).ForAnybody.ShouldBe(new DepositTerms(25m, null));
}