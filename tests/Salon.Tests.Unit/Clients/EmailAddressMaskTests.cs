using Salon.Services.Clients;

namespace Salon.Tests.Unit.Clients;

/// <summary>
/// Where an emailed code went (ADR 0149), as the code page shows it: the first letter and the domain stay, so the client
/// recognises the address, and the rest of the name is hidden from anyone looking over their shoulder.
/// </summary>
public class EmailAddressMaskTests
{
    [Theory]
    [InlineData("olivia@example.com", "o•••@example.com")]
    [InlineData("o@example.com", "o•••@example.com")]
    [InlineData("anna.k.smith@mail.co.uk", "a•••@mail.co.uk")]
    public void The_first_letter_and_the_domain_stay(string email, string masked)
        => EmailAddress.Mask(email).ShouldBe(masked);

    [Fact]
    public void The_length_of_the_name_is_not_given_away()
        => EmailAddress.Mask("a@example.com").Length.ShouldBe(EmailAddress.Mask("abcdefghij@example.com").Length);

    [Fact]
    public void A_blank_address_is_refused()
        => Should.Throw<ArgumentException>(() => EmailAddress.Mask(string.Empty));
}