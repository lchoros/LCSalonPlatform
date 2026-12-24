using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Salon.Core.Booking;
using Salon.Services.Clients;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Booking;

/// <summary>
/// The booking code by email (ADR 0149). Text codes cost the salon money on every request, so they are off unless
/// <c>Features:TextCodes</c> turns them on: the code then goes to the email address typed on the form, which becomes
/// required, and nothing is texted. The emailed code proves the address, not the number, so it signs in only the card
/// that holds that address; a card found by the number alone gets the booking, as it does with codes off, and no session.
/// The test host keeps text codes on for the older tests; these switch them off as a salon has them by default.
/// </summary>
public partial class PublicBookingTests
{
    [Fact]
    public async Task Without_text_codes_the_booking_code_goes_by_email_and_nothing_is_texted()
    {
        await using var host = TextCodesOff();
        using var client = ClientOf(host, HostA);

        var form = await GetAsync(client, DetailsPath(At(10, 0), _annaId));
        form.ShouldContain("data-testid=\"email-hint\"");
        form.ShouldContain("We'll email a 6-digit code to this address to confirm your booking.");
        form.ShouldNotContain("We'll text a 6-digit code");

        var verifyPath = await StartAsync(client, Fields(At(10, 0), _annaId));

        var email = EmailsOf(host).Messages.ShouldHaveSingleItem();
        email.To.ShouldBe(OliviaEmail);
        email.Subject.ShouldBe("Your Studio 20 booking code");
        var code = CodeIn(email.TextBody.ShouldNotBeNull());
        SmsOf(host).Messages.ShouldBeEmpty("a text costs money; the code went by email");
        (await VerificationsAsync(_studio.Id)).ShouldHaveSingleItem().Channel.ShouldBe(CodeChannel.Email);
        var page = await GetAsync(client, verifyPath);
        page.ShouldContain("We've emailed a 6-digit code to o•••@example.com.");
        page.ShouldContain("Enter the code we emailed you");
        page.ShouldNotContain("texted");
        page.ShouldNotContain(OliviaEmail);

        var booked = await PostCodeAsync(client, verifyPath, code);

        booked.StatusCode.ShouldBe(HttpStatusCode.Redirect, await booked.Content.ReadAsStringAsync());
        (await AppointmentsAsync(_studio.Id)).ShouldHaveSingleItem().Start.ShouldBe(At(10, 0));
        var card = (await ClientsAsync(_studio.Id)).ShouldHaveSingleItem();
        (card.Phone, card.Email).ShouldBe((PhoneE164, OliviaEmail));
        LiveCookies(booked, ClientCookie).ShouldNotBeEmpty("a new card made from the proven address is the client's own: the code signs them in");
    }

    [Fact]
    public async Task Without_text_codes_a_booking_needs_an_email_address_to_send_the_code_to()
    {
        await using var host = TextCodesOff();
        using var client = ClientOf(host, HostA);
        var fields = Fields(At(10, 0), _annaId);
        fields["Email"] = "  ";

        var response = await PostDetailsAsync(client, fields);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
        html.ShouldContain("Enter your email address: we email you a code to confirm the booking.");
        (await VerificationsAsync(_studio.Id)).ShouldBeEmpty();
        EmailsOf(host).Messages.ShouldBeEmpty();
        SmsOf(host).Messages.ShouldBeEmpty();
    }

    [Fact]
    public async Task Codes_to_one_email_address_stop_after_three_in_an_hour_whatever_the_number()
    {
        await using var host = TextCodesOff();
        using var client = ClientOf(host, HostA);
        string[] phones = ["07700 900121", "07700 900122", "07700 900124"];
        foreach (var phone in phones)
        {
            var fields = Fields(At(10, 0), _annaId);
            fields["Phone"] = phone;
            await StartAsync(client, fields);
        }

        var fourth = Fields(At(10, 0), _annaId);
        fourth["Phone"] = "07700 900125";
        var refused = await PostDetailsAsync(client, fourth);

        refused.StatusCode.ShouldBe(HttpStatusCode.OK);
        WebUtility.HtmlDecode(await refused.Content.ReadAsStringAsync()).ShouldContain("We have already sent several codes to this email address. Please wait an hour and try again.");
        EmailsOf(host).Messages.Count.ShouldBe(3);
    }

    [Fact]
    public async Task An_emailed_code_books_on_the_card_with_that_address_and_signs_it_in()
    {
        // The address is on a card with another number: the proven address decides, and the card keeps its number.
        var cardId = await CardAsync("Olivia", "Brown", "07700 900999", OliviaEmail);
        await using var host = TextCodesOff();
        using var client = ClientOf(host, HostA);

        var verifyPath = await StartAsync(client, Fields(At(10, 0), _annaId));
        var booked = await PostCodeAsync(client, verifyPath, CodeIn(EmailsOf(host).Messages.ShouldHaveSingleItem().TextBody!));

        booked.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await AppointmentsAsync(_studio.Id)).ShouldHaveSingleItem().ClientId.ShouldBe(cardId);
        var card = (await ClientsAsync(_studio.Id)).ShouldHaveSingleItem();
        card.Phone.ShouldBe("+447700900999");
        LiveCookies(booked, ClientCookie).ShouldNotBeEmpty();
    }

    [Theory]
    [InlineData("olivia.home@example.com")]
    [InlineData(null)]
    public async Task A_number_on_somebody_s_card_is_proven_by_a_text_whatever_address_is_typed(string? addressOnCard)
    {
        // Somebody types a regular's number with their own address. An emailed code would only prove that address, so the
        // code goes to the number: without that phone in hand nothing is booked and nobody gets into the card.
        var cardId = await CardAsync("Olivia", "Brown", Phone, addressOnCard!);
        await using var host = TextCodesOff();
        using var client = ClientOf(host, HostA);
        var fields = Fields(At(10, 0), _annaId);
        fields["Email"] = "someone.else@example.com";

        var verifyPath = await StartAsync(client, fields);

        EmailsOf(host).Messages.ShouldBeEmpty("the typed address must not receive a code for another client's number");
        (await GetAsync(client, verifyPath)).ShouldContain("Enter the code we texted you");
        (await AppointmentsAsync(_studio.Id)).ShouldBeEmpty();

        var booked = await PostCodeAsync(client, verifyPath, SmsOf(host).LastCodeFor(PhoneE164)!);

        booked.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await AppointmentsAsync(_studio.Id)).ShouldHaveSingleItem().ClientId.ShouldBe(cardId);
        (await ClientsAsync(_studio.Id)).ShouldHaveSingleItem().Email.ShouldBe(addressOnCard, "the typed address was not proven");
        LiveCookies(booked, ClientCookie).ShouldNotBeEmpty("the number was proven");
    }

    [Fact]
    public async Task A_client_whose_card_has_both_the_number_and_the_address_gets_an_email_not_a_text()
    {
        await CardAsync("Olivia", "Brown", Phone, OliviaEmail);
        await using var host = TextCodesOff();
        using var client = ClientOf(host, HostA);

        await StartAsync(client, Fields(At(10, 0), _annaId));

        EmailsOf(host).Messages.ShouldHaveSingleItem().To.ShouldBe(OliviaEmail);
        SmsOf(host).Messages.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_same_number_in_another_salon_does_not_change_how_the_code_goes()
    {
        await CreateClientAsync(_polish.Id, "Olivia", "Brown", PhoneE164);
        await using var host = TextCodesOff();
        using var client = ClientOf(host, HostA);

        await StartAsync(client, Fields(At(10, 0), _annaId));

        EmailsOf(host).Messages.ShouldHaveSingleItem();
        SmsOf(host).Messages.ShouldBeEmpty("another salon's clients are not this salon's business");
    }

    private WebApplicationFactory<Program> TextCodesOff()
        => factory.WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?> { ["Features:TextCodes"] = "false" })));

    private static string CodeIn(string body)
    {
        var code = SixDigits().Match(body).Value;
        code.Length.ShouldBe(6, "the email carries the code");
        return code;
    }

    [GeneratedRegex(@"\b\d{6}\b")]
    private static partial Regex SixDigits();
}