using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Salon.Core.Appointments;
using Salon.Core.Booking;
using Salon.Core.Domain;
using Salon.Core.Identity;
using Salon.Core.Messaging;
using Salon.Core.Payments;
using Salon.Core.Settings;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Services.Appointments;
using Salon.Services.ClientPortal;
using Salon.Services.Clients;
using Salon.Services.Payments;
using Salon.Services.Settings;
using Salon.Tests.Integration.Clients;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Payments;

/// <summary>
/// The money of a visit that is cancelled (ADR 0173): the client is told what happens to it before they confirm, all of
/// it goes back when they were in time or the salon cancelled, and after a late cancellation they may ask and the salon
/// decides. The visit is ten days away unless a test says otherwise; a cut is £20.
/// </summary>
[Collection(SharedDatabase.Name)]
public partial class MoneyBackTests(SalonWebApplicationFactory factory) : IAsyncLifetime
{
    private const string HostA = "studio-20.localhost";
    private const string HostB = "salon-pl.localhost";
    private const int TwoWeeks = 14 * 24;

    private static readonly DateTimeZone London = DateTimeZoneProviders.Tzdb["Europe/London"];

    private readonly Instant _now = SystemClock.Instance.GetCurrentInstant();
    private Tenant _studio = null!;
    private Tenant _polish = null!;
    private Guid _staffId;
    private Guid _serviceId;
    private Guid _clientId;
    private int _visits;

    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        factory.Emails.Clear();
        factory.Sms.Clear();
        _studio = await factory.CreateTenantAsync("studio-20", name: "Studio 20");
        _polish = await factory.CreateTenantAsync("salon-pl", "pl-PL", "PLN", "Salon PL");
        (_staffId, _serviceId) = await VisitSeed.SalonAsync(factory, _studio.Id);
        _clientId = await VisitSeed.ClientAsync(factory, _studio.Id, "Olivia", "Brown", "+447700900123", "olivia@example.com");
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task In_time_the_client_is_promised_the_whole_deposit_before_and_after_they_cancel()
    {
        await PolicyAsync(48);
        var visit = await VisitAsync(deposit: 8m);
        using var client = await SignedInAsync(_clientId);

        var before = await GetAsync(client, CancelPath(visit));
        before.ShouldContain("You will get your £8.00 deposit back. The salon gives it back by hand, so it is not instant.");
        before.ShouldNotContain("data-testid=\"ask-money-back\"");

        var after = await CancelAsync(client, visit);
        after.ShouldContain("Your appointment has been cancelled.");
        after.ShouldContain("The salon will give you £8.00 back.");
        after.ShouldNotContain("data-testid=\"ask-money-back-form\"");
        (await StateAsync(visit)).ShouldBe(MoneyBackState.Due);
        (await RequestsAsync()).ShouldBeEmpty("there is nothing to ask for");
    }

    [Fact]
    public async Task Late_the_salon_decides_and_the_client_may_ask_with_a_reason_while_cancelling()
    {
        await PolicyAsync(TwoWeeks);
        var visit = await VisitAsync(deposit: 8m);
        using var client = await SignedInAsync(_clientId);

        var before = await GetAsync(client, CancelPath(visit));
        before.ShouldContain("You are cancelling late, so the salon decides whether you get your £8.00 deposit back.");
        before.ShouldContain("data-testid=\"ask-money-back\"");
        before.ShouldContain("Please do not write anything about your health.");
        before.ShouldNotContain("You will get");

        var after = await CancelAsync(client, visit, ("askMoneyBack", "true"), ("reason", "  My train was cancelled  "));

        after.ShouldContain("You asked for £8.00 back on ");
        after.ShouldNotContain("data-testid=\"ask-money-back-form\"");
        var request = (await RequestsAsync()).ShouldHaveSingleItem();
        (request.AppointmentId, request.Reason, request.KeptAt, request.TenantId).ShouldBe((visit, "My train was cancelled", null, _studio.Id));
        (await EntriesAsync()).ShouldHaveSingleItem().Kind.ShouldBe(ClientAccountEntryKind.DepositPaid, "nothing moves by itself");
    }

    [Fact]
    public async Task A_client_who_did_not_ask_while_cancelling_asks_later_and_only_once()
    {
        await PolicyAsync(TwoWeeks);
        var visit = await VisitAsync(deposit: 8m);
        using var client = await SignedInAsync(_clientId);
        var after = await CancelAsync(client, visit);
        after.ShouldContain("This visit was cancelled late, so the salon decides whether you get £8.00 back.");
        after.ShouldContain("data-testid=\"ask-money-back-form\"");
        (await RequestsAsync()).ShouldBeEmpty();

        // The same form five times at once, with more words than are kept.
        var answers = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => PostAsync(client, CancelPath(visit) + "/money-back", after, ("reason", new string('x', 400)))));

        answers.ShouldAllBe(a => a.StatusCode == HttpStatusCode.Redirect && a.Headers.Location!.OriginalString == CancelPath(visit));
        (await RequestsAsync()).ShouldHaveSingleItem().Reason!.Length.ShouldBe(MoneyBackRequest.TextMaxLength);
        var page = await GetAsync(client, CancelPath(visit));
        page.ShouldContain("You asked for £8.00 back on ");
        page.ShouldNotContain("data-testid=\"ask-money-back-form\"");
        (await client.GetAsync(new Uri(CancelPath(visit) + "/money-back", UriKind.Relative))).Headers.Location!.OriginalString.ShouldBe(CancelPath(visit), "where signing in leads back to");
    }

    [Theory]
    [InlineData(48)]
    [InlineData(TwoWeeks)]
    public async Task A_visit_nothing_was_paid_for_says_nothing_about_money(int hours)
    {
        await PolicyAsync(hours);
        var visit = await VisitAsync(deposit: null);
        using var client = await SignedInAsync(_clientId);

        (await GetAsync(client, CancelPath(visit))).ShouldNotContain("money-back");
        (await CancelAsync(client, visit, ("askMoneyBack", "true"))).ShouldNotContain("money-back");
        (await RequestsAsync()).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_part_payment_counts_and_a_gift_voucher_is_never_promised_as_cash()
    {
        await PolicyAsync(48);
        var visit = await VisitAsync(deposit: 5m);
        await PartAsync(visit, 3m);
        await UseVoucherAsync(visit, 10m);
        var onlyVoucher = await VisitAsync(deposit: null);
        await ScopedAsync<IBookingService, Appointment>(s => s.MarkArrivedAsync(onlyVoucher));
        await UseVoucherAsync(onlyVoucher, 10m);
        using var client = await SignedInAsync(_clientId);

        (await GetAsync(client, CancelPath(visit))).ShouldContain("You will get back the £8.00 you paid.");
        (await CancelAsync(client, visit)).ShouldContain("The salon will give you £8.00 back.");
        (await GetAsync(client, CancelPath(onlyVoucher))).ShouldNotContain("money-back");
        (await CancelAsync(client, onlyVoucher)).ShouldNotContain("money-back");

        // What the ledger's own services would give back is what the client was promised.
        var bill = (await AccountAsync(s => s.GetBillAsync(visit))).ShouldNotBeNull();
        ((bill.GiveBack?.Amount ?? 0m) + (bill.DepositCanReturn ? bill.DepositHeld!.Value.Amount : 0m)).ShouldBe(8m);
    }

    [Fact]
    public async Task A_deposit_paid_with_a_voucher_is_not_promised_as_cash()
    {
        await PolicyAsync(48);
        var visit = await VisitAsync(deposit: null);
        await AccountAsync(s => s.RecordDepositAsync(visit, 8m, PaymentMethod.Voucher, null));
        using var client = await SignedInAsync(_clientId);

        (await GetAsync(client, CancelPath(visit))).ShouldContain("What you paid with a voucher does not come back as cash.");
        (await CancelAsync(client, visit)).ShouldContain("What you paid with a voucher does not come back as cash.");
    }

    [Fact]
    public async Task The_policy_at_the_moment_of_cancelling_counts_also_after_the_salon_changes_it()
    {
        await PolicyAsync(48, latePercent: 50);
        var inTime = await VisitAsync(deposit: 8m);
        using var client = await SignedInAsync(_clientId);
        await CancelAsync(client, inTime);

        await PolicyAsync(TwoWeeks, latePercent: 50);
        var late = await VisitAsync(deposit: 6m);
        await CancelAsync(client, late);
        (await StateAsync(inTime)).ShouldBe(MoneyBackState.Due, "it was in time then");
        (await AccountAsync(s => s.GetFeeAsync(inTime))).ShouldNotBeNull().Proposal.ShouldBeNull("and no late fee either");

        await PolicyAsync(0);
        (await StateAsync(late)).ShouldBe(MoneyBackState.SalonDecides, "it was late then");
    }

    [Fact]
    public async Task A_visit_the_salon_cancels_gives_everything_back_however_late()
    {
        await PolicyAsync(TwoWeeks);
        var visit = await VisitAsync(deposit: 8m);

        await ScopedAsync<IBookingService, Appointment>(s => s.CancelAsync(visit, byClient: false, null));

        (await StateAsync(visit)).ShouldBe(MoneyBackState.Due);
        (await ScopedAsync<IMoneyBackService, bool>(s => s.AskAsync(visit, null))).ShouldBeFalse("nothing to ask for");
    }

    [Theory]
    [InlineData("client", TwoWeeks, AppointmentStatus.CancelledByClient, true, MoneyBackState.SalonDecides)]
    [InlineData("client", 48, AppointmentStatus.CancelledByClient, false, MoneyBackState.Due)]
    [InlineData("salon", TwoWeeks, AppointmentStatus.CancelledBySalon, false, MoneyBackState.Due)]
    [InlineData("salon", 48, AppointmentStatus.CancelledBySalon, false, MoneyBackState.Due)]
    public async Task At_the_desk_who_is_cancelling_decides_whose_money_it_is(string by, int hours, AppointmentStatus status, bool late, MoneyBackState state)
    {
        await PolicyAsync(hours, latePercent: 50);
        var visit = await VisitAsync(deposit: 8m);
        using var desk = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Receptionist);

        var answer = await CancelAtTheDeskAsync(desk, visit, by);

        var row = await ScopedAsync<SalonDbContext, Appointment>(db => db.Appointments.AsNoTracking().SingleAsync(a => a.Id == visit));
        (row.Status, row.CancelledLate).ShouldBe((status, (bool?)late));
        (await StateAsync(visit)).ShouldBe(state);
        answer.Headers.Location!.OriginalString.StartsWith("/admin/payments/fees/", StringComparison.Ordinal).ShouldBe(late, "only a client's late cancellation may cost a fee");
        (await AccountAsync(s => s.GetFeeAsync(visit)) is { Proposal: not null }).ShouldBe(late);
        (await ToDoAsync()).ShouldBe(state == MoneyBackState.Due ? [visit] : []);

        // One message, and it says only that the visit is off: true whoever cancelled.
        await DispatchAsync();
        var email = factory.Emails.Messages.ShouldHaveSingleItem();
        email.Subject.ShouldBe("Your booking at Studio 20 has been cancelled");
        email.TextBody!.ShouldNotContain("salon has cancelled");
        using var client = await SignedInAsync(_clientId);
        (await GetAsync(client, CancelPath(visit))).ShouldContain(state == MoneyBackState.Due ? "The salon will give you £8.00 back." : "so the salon decides whether you get £8.00 back.");
        (await GetAsync(desk, $"/admin/appointments/calendar/{visit}")).ShouldContain(by == "client" ? "Cancelled by the client" : "Cancelled by the salon");
    }

    [Fact]
    public async Task A_client_who_phoned_late_can_ask_online_and_the_salon_can_keep_it()
    {
        await PolicyAsync(TwoWeeks);
        var visit = await VisitAsync(deposit: 8m);
        using var desk = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        await CancelAtTheDeskAsync(desk, visit, "client");
        using var client = await SignedInAsync(_clientId);

        await PostAsync(client, CancelPath(visit) + "/money-back", await GetAsync(client, CancelPath(visit)), ("reason", "Ill child"));

        (await ToDoAsync()).ShouldBe([visit]);
        (await KeepAsync(visit, null)).ShouldBe(KeepMoneyOutcome.Kept);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("somebody")]
    public async Task A_cancellation_that_does_not_say_who_changes_nothing(string? by)
    {
        var visit = await VisitAsync(deposit: 8m);
        using var desk = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);

        var answer = await CancelAtTheDeskAsync(desk, visit, by);

        answer.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await GetAsync(desk, answer.Headers.Location!.OriginalString)).ShouldContain("Nothing was cancelled. Say who is cancelling: the client or the salon.");
        (await ScopedAsync<SalonDbContext, AppointmentStatus>(db => db.Appointments.Where(a => a.Id == visit).Select(a => a.Status).SingleAsync())).ShouldBe(AppointmentStatus.Booked);
    }

    [Fact]
    public async Task A_client_who_phones_after_the_visit_began_is_late_even_without_a_free_period()
    {
        await PolicyAsync(0);
        var visit = await VisitAsync(deposit: 8m, start: _now - Duration.FromMinutes(20));
        using var desk = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);

        await CancelAtTheDeskAsync(desk, visit, "client");

        (await StateAsync(visit)).ShouldBe(MoneyBackState.SalonDecides);
    }

    [Fact]
    public async Task A_visit_the_salon_cancelled_before_it_was_asked_who_is_judged_by_the_policy_and_promises_nothing_when_late()
    {
        await PolicyAsync(TwoWeeks);
        var late = await VisitAsync(deposit: 8m);
        var inTime = await VisitAsync(deposit: 6m, start: _now + Duration.FromDays(20));
        foreach (var visit in new[] { late, inTime })
        {
            await ScopedAsync<IBookingService, Appointment>(s => s.CancelAsync(visit, byClient: false, null));
        }

        await ScopedAsync<SalonDbContext, int>(db => db.Appointments.ExecuteUpdateAsync(s => s.SetProperty(a => a.CancelledLate, (bool?)null)));

        (await ToDoAsync()).ShouldBe([inTime]);
        using var client = await SignedInAsync(_clientId);
        var page = await GetAsync(client, CancelPath(late));
        page.ShouldContain("This visit was cancelled late, so the salon decides whether you get £8.00 back.");
        await PostAsync(client, CancelPath(late) + "/money-back", page);
        (await ToDoAsync()).ShouldBe([inTime, late]);
    }

    [Theory]
    [InlineData(48, MoneyBackState.Due)]
    [InlineData(TwoWeeks, MoneyBackState.SalonDecides)]
    public async Task An_online_deposit_that_arrives_after_the_cancellation_follows_the_same_rules(int hours, MoneyBackState state)
    {
        await PolicyAsync(hours);
        var visit = await VisitAsync(deposit: null);
        await ScopedAsync<SalonDbContext, int>(db => db.Appointments.Where(a => a.Id == visit).ExecuteUpdateAsync(s => s.SetProperty(a => a.DepositAmount, 5m)));
        using var client = await SignedInAsync(_clientId);
        (await CancelAsync(client, visit)).ShouldNotContain("money-back");

        // The policy may even change while the gateway is on its way.
        await PolicyAsync(hours == 48 ? TwoWeeks : 48);
        (await AccountAsync(s => s.RecordOnlineDepositAsync(new OnlineDepositPayment(_studio.Id, visit, new Money(5m, "GBP"), "Payments.Stripe", "cs_test_late")))).ShouldBe(OnlineDepositOutcome.Recorded);

        (await StateAsync(visit)).ShouldBe(state);
        (await ToDoAsync()).ShouldBe(state == MoneyBackState.Due ? [visit] : []);
        (await GetAsync(client, CancelPath(visit))).ShouldContain(state == MoneyBackState.Due ? "The salon will give you £5.00 back." : "the salon decides whether you get £5.00 back.");
        await AccountAsync(s => s.ReturnDepositAsync(visit, PaymentMethod.Cash, null));
        (await StateAsync(visit)).ShouldBe(MoneyBackState.GivenBack);
    }

    [Fact]
    public async Task A_moved_visit_is_judged_by_its_new_time()
    {
        await PolicyAsync(TwoWeeks);
        var visit = await VisitAsync(deposit: 8m);
        await using (var scope = factory.CreateTenantScope(_studio.Id))
        {
            var later = _now + Duration.FromDays(30);
            await scope.ServiceProvider.GetRequiredService<SalonDbContext>().Appointments.Where(a => a.Id == visit)
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.Start, later).SetProperty(a => a.End, later + Duration.FromMinutes(30)));
        }

        using var client = await SignedInAsync(_clientId);
        (await GetAsync(client, CancelPath(visit))).ShouldContain("You will get your £8.00 deposit back.");
        await CancelAsync(client, visit);
        (await StateAsync(visit)).ShouldBe(MoneyBackState.Due);
    }

    [Fact]
    public async Task A_visit_of_several_services_is_judged_by_its_beginning_and_asked_for_once()
    {
        // The first part begins inside the 240 hours and the second one after them.
        await PolicyAsync(240);
        var group = Guid.CreateVersion7();
        var first = await VisitAsync(deposit: 8m, start: _now + Duration.FromHours(240) - Duration.FromMinutes(10), group: group);
        var second = await VisitAsync(deposit: 6m, start: _now + Duration.FromHours(240) + Duration.FromMinutes(20), group: group);
        using var client = await SignedInAsync(_clientId);
        (await GetAsync(client, CancelPath(second))).ShouldContain("so the salon decides whether you get your £14.00 deposit back.");

        var after = await CancelAsync(client, second, ("askMoneyBack", "true"), ("reason", "Ill child"));

        after.ShouldContain("You asked for £8.00 back on ");
        after.ShouldContain("You asked for £6.00 back on ");
        (await RequestsAsync()).Select(r => (r.AppointmentId, r.Reason)).ShouldBe([(first, "Ill child"), (second, "Ill child")], ignoreOrder: true);
    }

    [Fact]
    public async Task The_link_of_one_client_tells_and_asks_nothing_about_another_visit_or_another_salon()
    {
        await PolicyAsync(TwoWeeks);
        var visit = await VisitAsync(deposit: 8m);
        using var client = await SignedInAsync(_clientId);
        var after = await CancelAsync(client, visit);

        using var elsewhere = factory.ClientFor(HostB);
        var theirs = await GetAsync(elsewhere, CancelPath(visit));
        theirs.ShouldNotContain("8,00");
        theirs.ShouldNotContain("money-back");
        await PostAsync(client, "/book/cancel/" + TokenOf(Guid.CreateVersion7()) + "/money-back", after, ("reason", "mine"));
        (await ScopedAsync<IMoneyBackService, bool>(s => s.AskAsync(visit, null), _polish.Id)).ShouldBeFalse();
        (await ScopedAsync<IMoneyBackService, VisitMoney>(s => s.GetForVisitAsync(visit), _polish.Id)).Cancelled.ShouldBeEmpty();
        (await RequestsAsync()).ShouldBeEmpty();
    }

    [Fact]
    public async Task Money_that_went_back_is_said_with_its_day_and_cannot_be_asked_for()
    {
        await PolicyAsync(TwoWeeks);
        var visit = await VisitAsync(deposit: 8m);
        await PartAsync(visit, 4m);
        using var client = await SignedInAsync(_clientId);
        var after = await CancelAsync(client, visit);

        await AccountAsync(s => s.ReturnDepositAsync(visit, PaymentMethod.Cash, null));
        var today = _now.InZone(London).Date.ToString("d MMMM yyyy", System.Globalization.CultureInfo.GetCultureInfo("en-GB"));
        var half = await GetAsync(client, CancelPath(visit));
        half.ShouldContain("so the salon decides whether you get £4.00 back.");
        half.ShouldContain($"£8.00 was given back on {today}.");

        await AccountAsync(s => s.RefundVisitAsync(visit, 4m, PaymentMethod.Cash, "Goodwill", null));
        await PostAsync(client, CancelPath(visit) + "/money-back", after);
        var all = await GetAsync(client, CancelPath(visit));
        all.ShouldContain($"£12.00 was given back on {today}.");
        all.ShouldNotContain("the salon decides");
        (await RequestsAsync()).ShouldBeEmpty();
    }

    [Fact]
    public async Task The_clients_copy_holds_the_request_a_merge_moves_it_and_erasing_takes_it_away()
    {
        await PolicyAsync(TwoWeeks);
        var visit = await VisitAsync(deposit: 8m);
        using var client = await SignedInAsync(_clientId);
        await CancelAsync(client, visit, ("askMoneyBack", "true"), ("reason", "My train was cancelled"));
        var kept = await VisitSeed.ClientAsync(factory, _studio.Id, "Olivia", "Browne");
        await using (var scope = factory.CreateTenantScope(_studio.Id))
        {
            await scope.ServiceProvider.GetRequiredService<IClientService>().MergeAsync(kept, _clientId, null);
        }

        var copy = (await ScopedAsync<IClientDataService, ClientDataCopy?>(s => s.GetCopyAsync(kept, null))).ShouldNotBeNull();
        var asked = copy.MoneyBack.ShouldHaveSingleItem();
        (asked.ServiceName, asked.Reason, asked.KeptAt).ShouldBe(("Cut", "My train was cancelled", null));
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Core.Identity.Role.Owner);
        (await GetAsync(owner, $"/admin/clients/{kept}/data")).ShouldContain("My train was cancelled");

        await AccountAsync(s => s.ReturnDepositAsync(visit, PaymentMethod.Cash, null));
        (await ScopedAsync<IClientDataService, ErasureResult>(s => s.EraseAsync(kept, null))).Outcome.ShouldBe(ErasureOutcome.Erased);
        (await RequestsAsync()).ShouldBeEmpty();
    }

    private static string TokenOf(Guid id) => (id.ToString("N") + id.ToString("N"))[..PublicBookingToken.Length];

    private static string CancelPath(Guid visit) => "/book/cancel/" + TokenOf(visit);

    /// <summary>A visit ahead that its client can open by its link, with a deposit in cash when one is named.</summary>
    private async Task<Guid> VisitAsync(decimal? deposit, Instant? start = null, Guid? group = null, Guid? client = null)
    {
        var visit = await VisitSeed.AppointmentAsync(factory, _studio.Id, client ?? _clientId, _staffId, _serviceId, start ?? _now + Duration.FromDays(10) + Duration.FromHours(_visits++), AppointmentStatus.Booked);
        await using (var scope = factory.CreateTenantScope(_studio.Id))
        {
            var token = TokenOf(visit);
            await scope.ServiceProvider.GetRequiredService<SalonDbContext>().Appointments.Where(a => a.Id == visit)
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.PublicToken, token).SetProperty(a => a.VisitGroupId, group));
        }

        if (deposit is { } amount)
        {
            await AccountAsync(s => s.RecordDepositAsync(visit, amount, PaymentMethod.Cash, null));
        }

        return visit;
    }

    /// <summary>A part of the price, taken as the desk does it: once the client has arrived.</summary>
    private async Task PartAsync(Guid visit, decimal amount)
    {
        await ScopedAsync<IBookingService, Appointment>(s => s.MarkArrivedAsync(visit));
        await AccountAsync(s => s.PayPartAsync(visit, amount, PaymentMethod.Cash, null));
    }

    /// <summary>A browser the client signed in with, by their personal link (ADR 0113).</summary>
    private async Task<HttpClient> SignedInAsync(Guid clientId)
    {
        var link = (await ScopedAsync<IClientAccessLinkService, string?>(s => s.IssueForMessageAsync(clientId, MessageChannel.Email))).ShouldNotBeNull();
        var browser = factory.ClientFor(HostA);
        (await browser.GetAsync(new Uri(new Uri(link).AbsolutePath, UriKind.Relative))).Headers.Location!.OriginalString.ShouldBe("/my-bookings");
        return browser;
    }

    /// <summary>The desk's form, as the day list and the calendar card post it.</summary>
    private static async Task<HttpResponseMessage> CancelAtTheDeskAsync(HttpClient desk, Guid visit, string? by)
    {
        var card = await GetAsync(desk, $"/admin/appointments/calendar/{visit}");
        return await PostAsync(desk, $"/admin/appointments/{visit}/cancel", card, by is null ? [] : [("by", by)]);
    }

    private async Task PolicyAsync(int hours, int latePercent = 0)
    {
        await using var scope = factory.CreateTenantScope(_studio.Id);
        await scope.ServiceProvider.GetRequiredService<ISettingService>().SaveAsync(new CancellationPolicySettings { FreeChangeHours = hours, LateCancellationFeePercent = latePercent });
    }

    private static async Task<string> CancelAsync(HttpClient client, Guid visit, params (string Key, string Value)[] fields)
    {
        var response = await PostAsync(client, CancelPath(visit), await GetAsync(client, CancelPath(visit)), fields);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    private async Task<MoneyBackState> StateAsync(Guid visit)
        => (await ScopedAsync<IMoneyBackService, VisitMoney>(s => s.GetForVisitAsync(visit))).Cancelled.ShouldHaveSingleItem().State;

    private async Task UseVoucherAsync(Guid visit, decimal amount)
    {
        var voucher = await ScopedAsync<IGiftVoucherService, VoucherSummary>(s => s.SellAsync(amount, PaymentMethod.Cash, null, null, null));
        await ScopedAsync<IGiftVoucherService, VoucherApplied>(s => s.ApplyAsync(visit, voucher.Code, null));
    }

    private Task<T> AccountAsync<T>(Func<IClientAccountService, Task<T>> act) => ScopedAsync(act);

    private async Task<T> ScopedAsync<TService, T>(Func<TService, Task<T>> act, Guid? tenantId = null)
        where TService : notnull
    {
        await using var scope = factory.CreateTenantScope(tenantId ?? _studio.Id);
        return await act(scope.ServiceProvider.GetRequiredService<TService>());
    }

    private Task<List<MoneyBackRequest>> RequestsAsync()
        => ScopedAsync<SalonDbContext, List<MoneyBackRequest>>(db => db.MoneyBackRequests.AsNoTracking().OrderBy(r => r.AskedAt).ToListAsync());

    private Task<List<ClientAccountEntry>> EntriesAsync()
        => ScopedAsync<SalonDbContext, List<ClientAccountEntry>>(db => db.ClientAccountEntries.AsNoTracking().OrderBy(e => e.At).ToListAsync());

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, string path, string pageWithToken, params (string Key, string Value)[] fields)
        => client.PostAsync(new Uri(path, UriKind.Relative), new FormUrlEncodedContent(
            [new KeyValuePair<string, string>("__RequestVerificationToken", IdentityTestClient.AntiForgeryToken(pageWithToken)), .. fields.Select(f => new KeyValuePair<string, string>(f.Key, f.Value))]));

    private static async Task<string> GetAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(new Uri(path, UriKind.Relative));
        response.StatusCode.ShouldBe(HttpStatusCode.OK, path);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }
}