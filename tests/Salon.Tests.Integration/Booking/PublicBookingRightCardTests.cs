using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Salon.Core.Clients;
using Salon.Core.Messaging;
using Salon.Data;
using Salon.Services.ClientPortal;
using Salon.Services.Clients;

namespace Salon.Tests.Integration.Booking;

/// <summary>
/// Whose card a booking goes on (ADR 0155). A number that was only typed may be a typing mistake: whoever really has it
/// must never be let in to the card it was typed on. And one address may serve a family: a booking by somebody else in
/// it is theirs, with the name and the number they typed, not the first person's.
/// </summary>
public partial class PublicBookingTests
{
    private const string BenEmail = "ben@example.com";

    [Fact]
    public async Task A_number_typed_with_an_emailed_code_is_kept_as_unproven_and_a_texted_code_proves_it()
    {
        await using var host = TextCodesOff();
        using var first = ClientOf(host, HostA);
        await BookByEmailAsync(host, first, Fields(At(10, 0), _annaId));
        (await ClientsAsync(_studio.Id)).ShouldHaveSingleItem().PhoneUnproven.ShouldBeTrue("only the address was proven");

        // The same person from another address of theirs: the number is on a card, so it is texted.
        using var second = ClientOf(host, HostA);
        var fields = Fields(At(12, 0), _annaId);
        fields["Email"] = "olivia.work@example.com";
        var booked = await PostCodeAsync(second, await StartAsync(second, fields), SmsOf(host).LastCodeFor(PhoneE164)!);

        booked.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        LiveCookies(booked, ClientCookie).ShouldNotBeEmpty("the number is hers and so is the name");
        var card = (await ClientsAsync(_studio.Id)).ShouldHaveSingleItem();
        (card.PhoneUnproven, card.Email).ShouldBe((false, OliviaEmail));
        (await AppointmentsAsync(_studio.Id)).ShouldAllBe(a => a.ClientId == card.Id);
    }

    [Fact]
    public async Task The_real_owner_of_a_mistyped_number_gets_a_card_of_their_own_and_never_the_strangers()
    {
        // Olivia books by email and mistypes her mobile: it is Ben's.
        await using var host = TextCodesOff();
        using var olivia = ClientOf(host, HostA);
        await BookByEmailAsync(host, olivia, Fields(At(10, 0), _annaId));
        var oliviaCard = (await ClientsAsync(_studio.Id)).ShouldHaveSingleItem().Id;

        using var ben = ClientOf(host, HostA);
        var booked = await PostCodeAsync(ben, await StartAsync(ben, BensFields(At(12, 0))), SmsOf(host).LastCodeFor(PhoneE164)!);

        booked.StatusCode.ShouldBe(HttpStatusCode.Redirect, await booked.Content.ReadAsStringAsync());
        var cards = await ClientsAsync(_studio.Id);
        cards.Count.ShouldBe(2);
        var bens = cards.Single(c => c.Id != oliviaCard);
        (bens.FirstName, bens.Phone, bens.PhoneUnproven).ShouldBe(("Ben", PhoneE164, false));
        var hers = cards.Single(c => c.Id == oliviaCard);
        (hers.Phone, hers.PhoneUnproven, hers.Email).ShouldBe((null, false, OliviaEmail), "the number was never hers");
        var visits = await AppointmentsAsync(_studio.Id);
        visits.Single(a => a.Start == At(10, 0)).ClientId.ShouldBe(oliviaCard);
        visits.Single(a => a.Start == At(12, 0)).ClientId.ShouldBe(bens.Id);

        LiveCookies(booked, ClientCookie).ShouldNotBeEmpty("his own card");
        var step = await GetAsync(ben, DetailsPath(At(14, 0), _annaId));
        step.ShouldContain("data-testid=\"signed-in-name\">Ben Carter<");
        step.ShouldNotContain("Olivia");
    }

    [Fact]
    public async Task A_number_the_salon_entered_or_a_text_proved_stays_on_its_card_whatever_name_is_typed()
    {
        // A short name or a family phone: the salon knows whose card this is, and the text proved the number.
        var cardId = await CardAsync("Olivia", "Brown", Phone, OliviaEmail);
        await using var host = TextCodesOff();
        using var client = ClientOf(host, HostA);

        await PostCodeAsync(client, await StartAsync(client, BensFields(At(10, 0))), SmsOf(host).LastCodeFor(PhoneE164)!);

        (await ClientsAsync(_studio.Id)).ShouldHaveSingleItem().Id.ShouldBe(cardId);
        (await AppointmentsAsync(_studio.Id)).ShouldHaveSingleItem().ClientId.ShouldBe(cardId);
    }

    [Fact]
    public async Task A_client_who_mistyped_the_number_puts_it_right_by_booking_again()
    {
        await using var host = TextCodesOff();
        using var first = ClientOf(host, HostA);
        await BookByEmailAsync(host, first, Fields(At(10, 0), _annaId));

        using var second = ClientOf(host, HostA);
        var fields = Fields(At(12, 0), _annaId);
        fields["Phone"] = "07700 900124";
        await BookByEmailAsync(host, second, fields);

        var card = (await ClientsAsync(_studio.Id)).ShouldHaveSingleItem();
        (card.Phone, card.PhoneUnproven).ShouldBe(("+447700900124", true));
    }

    [Fact]
    public async Task Somebody_else_with_a_shared_address_is_booked_under_their_own_name_and_number()
    {
        var mum = await CardAsync("Olivia", "Brown", "07700 900999", OliviaEmail);
        await using var host = TextCodesOff();
        using var daughter = ClientOf(host, HostA);
        var fields = Fields(At(10, 0), _annaId);
        fields["FirstName"] = "Lily";

        await BookByEmailAsync(host, daughter, fields);

        var cards = await ClientsAsync(_studio.Id);
        cards.Count.ShouldBe(2);
        var lily = cards.Single(c => c.Id != mum);
        (lily.FirstName, lily.LastName, lily.Phone, lily.Email, lily.PhoneUnproven).ShouldBe(("Lily", "Brown", PhoneE164, null, true));
        cards.Single(c => c.Id == mum).Email.ShouldBe(OliviaEmail);
        (await AppointmentsAsync(_studio.Id)).ShouldHaveSingleItem().ClientId.ShouldBe(lily.Id);
    }

    [Fact]
    public async Task A_shared_address_proven_first_still_needs_a_text_for_another_persons_number()
    {
        // "Get started" keeps the proven address for the form. Without a text, one address could book as any number of
        // people and pass the limit for new clients (ADR 0149).
        await using var host = GetStartedOn();
        using var daughter = ClientOf(host, HostA);
        await ProveAsync(host, daughter, OliviaEmail);
        var mum = await CardAsync("Olivia", "Brown", "07700 900999", OliviaEmail);
        var fields = Fields(At(10, 0), _annaId);
        fields["FirstName"] = "Lily";

        var asked = await PostAsync(daughter, $"/book/{_serviceId}/details", fields, await GetAsync(daughter, DetailsPath(At(10, 0), _annaId)));

        asked.Headers.Location!.OriginalString.ShouldStartWith("/book/verify/");
        (await AppointmentsAsync(_studio.Id)).ShouldBeEmpty();
        await PostCodeAsync(daughter, asked.Headers.Location.OriginalString, SmsOf(host).LastCodeFor(PhoneE164)!);
        var lily = (await ClientsAsync(_studio.Id)).Single(c => c.Id != mum);
        (lily.FirstName, lily.Phone, lily.Email, lily.PhoneUnproven).ShouldBe(("Lily", PhoneE164, null, false));
    }

    [Fact]
    public async Task An_unproven_number_is_never_texted_a_link_or_a_code_that_opens_the_card()
    {
        await using var host = TextCodesOff();
        using var client = ClientOf(host, HostA);
        await BookByEmailAsync(host, client, Fields(At(10, 0), _annaId));
        var card = (await ClientsAsync(_studio.Id)).ShouldHaveSingleItem().Id;

        await using var scope = factory.CreateTenantScope(_studio.Id);
        var links = scope.ServiceProvider.GetRequiredService<IClientAccessLinkService>();
        (await links.IssueForMessageAsync(card, MessageChannel.Sms)).ShouldBeNull("a text may reach a stranger");
        (await links.IssueForMessageAsync(card, MessageChannel.Email)).ShouldNotBeNull("the address was proven");

        factory.Sms.Clear();
        await scope.ServiceProvider.GetRequiredService<IClientPortalService>().RequestCodeAsync(Phone);
        factory.Sms.Messages.ShouldBeEmpty("\"My bookings\" by text opens the card of a number: not of one nobody proved");
    }

    [Fact]
    public async Task A_number_the_desk_changes_counts_as_the_salons_own_and_a_merge_carries_the_mark()
    {
        await using var host = TextCodesOff();
        using var client = ClientOf(host, HostA);
        await BookByEmailAsync(host, client, Fields(At(10, 0), _annaId));
        var online = (await ClientsAsync(_studio.Id)).ShouldHaveSingleItem().Id;
        var kept = await CardAsync("Olivia", "Brown", null!, "olivia.home@example.com");

        await using (var scope = factory.CreateTenantScope(_studio.Id))
        {
            var clients = scope.ServiceProvider.GetRequiredService<IClientService>();
            await clients.UpdateDetailsAsync(online, "Olivia", "Brown", Phone, OliviaEmail, "Saved without touching the number");
            (await PhoneOfAsync(online)).ShouldBe((PhoneE164, true));
            await clients.MergeAsync(kept, online, byUserId: null);
        }

        (await PhoneOfAsync(kept)).ShouldBe((PhoneE164, true));
        (await PhoneOfAsync(online)).ShouldBe((null, false));
        await using (var scope = factory.CreateTenantScope(_studio.Id))
        {
            await scope.ServiceProvider.GetRequiredService<IClientService>().UpdateDetailsAsync(kept, "Olivia", "Brown", "07700 900124", "olivia.home@example.com", null);
        }

        (await PhoneOfAsync(kept)).ShouldBe(("+447700900124", false));
    }

    private static Dictionary<string, string> BensFields(NodaTime.Instant start)
    {
        var fields = Fields(start);
        (fields["FirstName"], fields["LastName"], fields["Email"]) = ("Ben", "Carter", BenEmail);
        return fields;
    }

    private async Task BookByEmailAsync(Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> host, HttpClient client, Dictionary<string, string> fields)
    {
        var verifyPath = await StartAsync(client, fields);
        var booked = await PostCodeAsync(client, verifyPath, CodeIn(EmailsOf(host).Messages[^1].TextBody!));
        booked.StatusCode.ShouldBe(HttpStatusCode.Redirect, await booked.Content.ReadAsStringAsync());
    }

    private async Task<(string? Phone, bool Unproven)> PhoneOfAsync(Guid clientId)
    {
        await using var scope = factory.CreateTenantScope(_studio.Id);
        var card = await scope.ServiceProvider.GetRequiredService<SalonDbContext>().Clients.AsNoTracking().SingleAsync((Client c) => c.Id == clientId);
        return (card.Phone, card.PhoneUnproven);
    }
}