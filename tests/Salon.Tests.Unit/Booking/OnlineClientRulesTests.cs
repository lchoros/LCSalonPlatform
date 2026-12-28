using NodaTime;
using Salon.Core.Booking;
using Salon.Core.Clients;

namespace Salon.Tests.Unit.Booking;

/// <summary>Whether what was typed online is the person on the card (ADR 0155).</summary>
public class OnlineClientRulesTests
{
    private const string Phone = "+447700900123";

    [Theory]
    [InlineData("Olivia", "Brown", "+447700900999", true)]
    [InlineData("OLIVIA", "Smith", "+447700900999", true)]
    [InlineData("Lily", "Brown", Phone, true)]
    [InlineData("Lily", "Brown", "+447700900999", false)]
    public void The_holder_of_an_address_agrees_in_first_name_or_number(string first, string last, string phone, bool same)
        => OnlineClientRules.IsHolderOfAddress(Card(unproven: false), Typed(first, last, phone)).ShouldBe(same);

    [Theory]
    [InlineData(true, "Ben", "Carter", true)]
    [InlineData(true, "Olivia", "Carter", true)]
    [InlineData(true, "olivia", "BROWN", false)]
    [InlineData(false, "Ben", "Carter", false)]
    public void A_number_was_typed_by_mistake_when_nobody_proved_it_and_the_full_name_is_another(bool unproven, string first, string last, bool mistake)
        => OnlineClientRules.WasTypedByMistake(Card(unproven), Typed(first, last, Phone)).ShouldBe(mistake);

    [Theory]
    [InlineData(CodeChannel.Text, true, true)]
    [InlineData(CodeChannel.Text, false, false)]
    [InlineData(CodeChannel.Email, true, false)]
    public void Only_a_texted_code_that_was_right_proves_the_number(CodeChannel channel, bool verified, bool proves)
    {
        var row = Typed("Olivia", "Brown", Phone);
        row.Channel = channel;
        row.VerifiedAt = verified ? Instant.FromUnixTimeSeconds(1) : null;

        OnlineClientRules.ProvesNumber(row).ShouldBe(proves);
    }

    private static Client Card(bool unproven) => new() { FirstName = "Olivia", LastName = "Brown", Phone = Phone, PhoneUnproven = unproven };

    private static PhoneVerification Typed(string first, string last, string phone)
        => new() { FirstName = first, LastName = last, PhoneE164 = phone, CodeSalt = string.Empty, CodeHash = string.Empty };
}