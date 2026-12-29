using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Salon.Core.Appointments;
using Salon.Core.Identity;
using Salon.Core.Payments;
using Salon.Data;
using Salon.Services.Appointments;
using Salon.Services.Events;
using Salon.Services.Payments;
using Salon.Tests.Integration.Clients;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Payments;

/// <summary>The salon's side of it: the list of money to give back, "keep the deposit", and the emails to the client.</summary>
public partial class MoneyBackTests
{
    private const string ListPath = "/admin/payments/money-back";

    [Fact]
    public async Task The_list_holds_what_is_due_and_asked_for_the_longest_waiting_first_and_empties_by_itself()
    {
        await PolicyAsync(TwoWeeks);
        var bySalon = await VisitAsync(deposit: 5m);
        var inTime = await VisitAsync(deposit: 6m, start: _now + Duration.FromDays(20));
        var asked = await VisitAsync(deposit: 7m);
        var notAsked = await VisitAsync(deposit: 8m);
        var nothingHeld = await VisitAsync(deposit: null);
        await VisitAsync(deposit: 9m);
        using var client = await SignedInAsync(_clientId);
        await CancelAsync(client, inTime);
        await CancelAsync(client, asked, ("askMoneyBack", "true"), ("reason", "My train was <cancelled>"));
        await CancelAsync(client, notAsked);
        await CancelAsync(client, nothingHeld);
        await ScopedAsync<IBookingService, Appointment>(s => s.CancelAsync(bySalon, byClient: false, null));

        (await ToDoAsync()).ShouldBe([inTime, asked, bySalon]);
        using var desk = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Receptionist);
        (await GetAsync(desk, "/admin")).ShouldContain("3 cancelled visits are waiting for money back.");
        var page = await GetAsync(desk, ListPath);
        page.ShouldContain("Olivia Brown");
        page.ShouldContain("Their reason: My train was <cancelled>");
        page.ShouldContain($"<a href=\"/admin/payments/deposits/{inTime}\"");
        page.ShouldContain($"action=\"{ListPath}/{asked}/keep\"");
        page.ShouldNotContain($"{ListPath}/{inTime}/keep", Case.Sensitive, "what is due cannot be kept");
        page.ShouldNotContain(notAsked.ToString());

        foreach (var visit in new[] { inTime, asked, bySalon })
        {
            await AccountAsync(s => s.ReturnDepositAsync(visit, PaymentMethod.Cash, null));
        }

        (await GetAsync(desk, ListPath)).ShouldContain("Nobody is waiting for money back.");
        (await GetAsync(desk, "/admin")).ShouldNotContain("money-back-notice");
    }

    [Fact]
    public async Task A_part_payment_goes_back_on_the_bill_after_the_deposit_went_back_on_its_own_page()
    {
        await PolicyAsync(48);
        var visit = await VisitAsync(deposit: 5m);
        await PartAsync(visit, 3m);
        await UseVoucherAsync(visit, 10m);
        using var client = await SignedInAsync(_clientId);
        await CancelAsync(client, visit);
        using var desk = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);

        var page = await GetAsync(desk, ListPath);
        page.ShouldContain("£8.00");
        page.ShouldContain($"<a href=\"/admin/payments/deposits/{visit}\"");
        await AccountAsync(s => s.ReturnDepositAsync(visit, PaymentMethod.Cash, null));
        page = await GetAsync(desk, ListPath);
        page.ShouldContain("£3.00");
        page.ShouldContain($"<a href=\"/admin/payments/checkout/{visit}\"");
        await AccountAsync(s => s.RefundVisitAsync(visit, 3m, PaymentMethod.Cash, "Cancelled in time", null));
        (await ToDoAsync()).ShouldBeEmpty("the voucher is not money to give back");
    }

    [Fact]
    public async Task The_salon_keeps_a_late_deposit_and_the_client_reads_its_note_by_email_and_on_their_page()
    {
        var visit = await AskedVisitAsync();
        using var desk = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Receptionist);
        var page = await GetAsync(desk, ListPath);

        var answers = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => PostAsync(desk, KeepPath(visit), page, ("note", "We could not fill the time.\r\nSorry."))));

        answers.ShouldAllBe(a => a.StatusCode == HttpStatusCode.Redirect && a.Headers.Location!.OriginalString == ListPath);
        var request = (await RequestsAsync()).ShouldHaveSingleItem();
        request.KeptAt.ShouldNotBeNull();
        request.KeptByUserId.ShouldNotBeNull();
        request.KeptNote.ShouldBe("We could not fill the time. Sorry.");
        (await ToDoAsync()).ShouldBeEmpty();
        (await EntriesAsync()).ShouldHaveSingleItem("no money moves");

        await DispatchAsync();
        var email = factory.Emails.Messages.Where(m => m.Subject.Contains("£8.00", StringComparison.Ordinal)).ShouldHaveSingleItem("four posts are one answer");
        email.To.ShouldBe("olivia@example.com");
        email.Subject.ShouldBe("About the £8.00 for your cancelled visit");
        email.TextBody!.ShouldContain("the salon has decided to keep the money.");
        email.TextBody!.ShouldContain("The salon says: We could not fill the time. Sorry.");
        factory.Sms.Messages.ShouldAllBe(m => !m.Body.Contains("8.00", StringComparison.Ordinal), "never by text");

        using var client = await SignedInAsync(_clientId);
        var theirs = await GetAsync(client, CancelPath(visit));
        theirs.ShouldContain("The salon has decided to keep £8.00.");
        theirs.ShouldContain("The salon says: We could not fill the time. Sorry.");
        theirs.ShouldNotContain("data-testid=\"ask-money-back-form\"");
    }

    [Fact]
    public async Task A_keep_without_a_note_leaves_its_line_out_of_the_email()
    {
        var visit = await AskedVisitAsync();
        (await KeepAsync(visit, "   ")).ShouldBe(KeepMoneyOutcome.Kept);

        await DispatchAsync();

        factory.Emails.Messages.Single(m => m.Subject.StartsWith("About the £8.00", StringComparison.Ordinal)).TextBody!.ShouldNotContain("The salon says");
    }

    [Fact]
    public async Task A_deposit_going_back_at_the_same_moment_as_keep_wins_and_the_client_hears_only_that()
    {
        var visit = await AskedVisitAsync();
        Task<KeepMoneyOutcome> keep;
        await using (var scope = factory.CreateTenantScope(_studio.Id))
        {
            var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
            await using var transaction = await db.Database.BeginTransactionAsync();
            await scope.ServiceProvider.GetRequiredService<IClientAccountService>().ReturnDepositAsync(visit, PaymentMethod.Cash, null);

            // The return is written but not committed: "keep" has to wait for it, and then sees it.
            keep = KeepAsync(visit, null);
            await Task.WhenAny(keep, Task.Delay(TimeSpan.FromMilliseconds(500)));
            keep.IsCompleted.ShouldBeFalse("it waits for the visit's lock");
            await transaction.CommitAsync();
        }

        (await keep).ShouldBe(KeepMoneyOutcome.NotOpen);
        (await RequestsAsync()).ShouldHaveSingleItem().KeptAt.ShouldBeNull();
        (await StateAsync(visit)).ShouldBe(MoneyBackState.GivenBack);
        await DispatchAsync();
        factory.Emails.Messages.Count(m => m.Subject == "Studio 20 has given you £8.00 back").ShouldBe(1);
        factory.Emails.Messages.ShouldNotContain(m => m.Subject.StartsWith("About the", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Money_handed_back_after_a_keep_is_still_recorded_and_told()
    {
        var visit = await AskedVisitAsync();
        await KeepAsync(visit, null);

        await AccountAsync(s => s.ReturnDepositAsync(visit, PaymentMethod.Cash, null));

        (await StateAsync(visit)).ShouldBe(MoneyBackState.GivenBack);
        await DispatchAsync();
        factory.Emails.Messages.ShouldContain(m => m.Subject == "Studio 20 has given you £8.00 back");
        factory.Emails.Messages.ShouldNotContain(m => m.Subject.StartsWith("About the", StringComparison.Ordinal), "the salon changed its mind before the email went out");
    }

    [Fact]
    public async Task Money_given_back_for_a_visit_that_stands_sends_nothing()
    {
        await PolicyAsync(48);
        var visit = await VisitAsync(deposit: 8m);

        await AccountAsync(s => s.ReturnDepositAsync(visit, PaymentMethod.Cash, null));
        await DispatchAsync();

        factory.Emails.Messages.ShouldBeEmpty("the client is at the desk");
    }

    [Fact]
    public async Task Only_an_open_late_request_can_be_answered_with_keep()
    {
        await PolicyAsync(TwoWeeks);
        var due = await VisitAsync(deposit: 6m, start: _now + Duration.FromDays(20));
        var notAsked = await VisitAsync(deposit: 8m);
        var standing = await VisitAsync(deposit: 8m);
        using var client = await SignedInAsync(_clientId);
        await CancelAsync(client, due);
        await CancelAsync(client, notAsked);

        (await KeepAsync(due, null)).ShouldBe(KeepMoneyOutcome.NotOpen);
        (await KeepAsync(notAsked, null)).ShouldBe(KeepMoneyOutcome.NotOpen);
        (await KeepAsync(standing, null)).ShouldBe(KeepMoneyOutcome.NotOpen);
        (await KeepAsync(Guid.CreateVersion7(), null)).ShouldBe(KeepMoneyOutcome.NotFound);
    }

    [Fact]
    public async Task The_list_and_its_answer_need_the_tills_permission_and_stay_inside_the_salon()
    {
        var visit = await AskedVisitAsync();
        using var stylist = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Staff);
        (await stylist.GetAsync(new Uri(ListPath, UriKind.Relative))).StatusCode.ShouldNotBe(HttpStatusCode.OK);
        (await GetAsync(stylist, "/admin")).ShouldNotContain("money-back-notice");

        using var elsewhere = await factory.SignedInClientAsync(HostB, _polish.Id, Role.Owner);
        var theirs = await GetAsync(elsewhere, ListPath);
        theirs.ShouldContain("Nikt nie czeka na zwrot pieniędzy.");
        var form = await GetAsync(elsewhere, "/admin/settings/cancellation-policy");
        (await PostAsync(elsewhere, KeepPath(visit), form, ("note", "x"))).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        using var desk = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        await PostAsync(desk, KeepPath(visit), await GetAsync(desk, ListPath), ("note", new string('x', 301)));
        (await GetAsync(desk, ListPath)).ShouldContain("role=\"alert\"");
        (await RequestsAsync()).ShouldHaveSingleItem().KeptAt.ShouldBeNull();
    }

    private static string KeepPath(Guid visit) => $"{ListPath}/{visit}/keep";

    /// <summary>A visit with an £8 deposit, cancelled late by its client, who asked for the money.</summary>
    private async Task<Guid> AskedVisitAsync()
    {
        await PolicyAsync(TwoWeeks);
        var visit = await VisitAsync(deposit: 8m);
        using var client = await SignedInAsync(_clientId);
        await CancelAsync(client, visit, ("askMoneyBack", "true"));
        return visit;
    }

    private Task<KeepMoneyOutcome> KeepAsync(Guid visit, string? note)
        => ScopedAsync<IMoneyBackService, KeepMoneyOutcome>(s => s.KeepAsync(visit, note, null));

    private async Task<Guid[]> ToDoAsync()
        => [.. (await ScopedAsync<IMoneyBackService, IReadOnlyList<CancelledVisitMoney>>(s => s.ListToDoAsync())).Select(v => v.AppointmentId)];

    private async Task DispatchAsync()
    {
        await using var scope = factory.CreateTenantScope(null);
        await scope.ServiceProvider.GetRequiredService<IOutboxDispatcher>().DispatchPendingAsync();
    }
}