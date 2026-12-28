using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Salon.Core.Appointments;
using Salon.Core.Domain;
using Salon.Core.Identity;
using Salon.Core.Payments;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Services.Appointments;
using Salon.Services.Clients;
using Salon.Services.Payments;
using Salon.Services.Reports;
using Salon.Tests.Integration.Clients;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Payments;

/// <summary>
/// Money given back for a visit that was paid (ADR 0168): recorded with its reason, taken off the day's takings, never
/// more than was paid for the visit itself, and never a reason for the client to owe it again. A cut is £20.
/// </summary>
[Collection(SharedDatabase.Name)]
public class VisitRefundTests(SalonWebApplicationFactory factory) : IAsyncLifetime
{
    private const string HostA = "studio-20.localhost";
    private const string HostB = "salon-pl.localhost";
    private const string Reason = "The colour did not take";

    private static readonly DateTimeZone London = DateTimeZoneProviders.Tzdb["Europe/London"];
    private static readonly Instant Now = SystemClock.Instance.GetCurrentInstant();
    private static readonly LocalDate Today = Now.InZone(London).Date;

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
        _studio = await factory.CreateTenantAsync("studio-20", name: "Studio 20");
        _polish = await factory.CreateTenantAsync("salon-pl", "pl-PL", "PLN", "Salon PL");
        (_staffId, _serviceId) = await VisitSeed.SalonAsync(factory, _studio.Id);
        _clientId = await VisitSeed.ClientAsync(factory, _studio.Id, "Olivia", "Brown", "+447700900123", "olivia@example.com");
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Part_of_a_paid_visit_goes_back_and_every_total_is_that_much_less_while_the_visit_stays_paid()
    {
        var user = await factory.CreateUserAsync(_studio.Id, "desk@studio-20.test", Role.Receptionist);
        var visit = await PaidVisitAsync();

        var bill = await AccountAsync(s => s.RefundVisitAsync(visit, 7.50m, PaymentMethod.Cash, "  " + Reason + " ", user.Id));

        (bill.Outstanding.Amount, bill.HasSomethingToPay, bill.Payment?.Amount.Amount, bill.Status, bill.GiveBack?.Amount).ShouldBe((0m, false, 20m, AppointmentStatus.Completed, 12.50m));
        var refund = bill.Refunds.ShouldHaveSingleItem();
        (refund.Amount.Amount, refund.Method, refund.Reason, refund.ByName).ShouldBe((7.50m, PaymentMethod.Cash, Reason, user.DisplayName));
        var line = (await EntriesAsync())[^1];
        (line.Kind, line.Amount, line.Method, line.Note, line.ClientId, line.AppointmentId, line.ByUserId).ShouldBe((ClientAccountEntryKind.VisitRefund, 7.50m, PaymentMethod.Cash, Reason, _clientId, visit, user.Id));
        line.ProviderSystemName.ShouldNotBeNullOrEmpty();

        var till = await ScopedAsync<ICashUpService, CashDay>(s => s.GetDayAsync(null));
        till.Totals.Select(t => (t.Method, t.Amount.Amount)).ShouldBe([(PaymentMethod.Cash, -7.50m), (PaymentMethod.CardAtSalonTerminal, 20m)]);
        (till.Takings.Amount, till.ExpectedCash.Amount).ShouldBe((12.50m, -7.50m));
        var report = await ReportAsync();
        report.Takings.Total.Amount.ShouldBe(12.50m);
        report.Takings.ByKind.Select(k => (k.Kind, k.Amount.Amount)).ShouldBe([(ClientAccountEntryKind.VisitPayment, 20m), (ClientAccountEntryKind.VisitRefund, -7.50m)]);
        (report.UnpaidCount, report.Visits.Completed).ShouldBe((0, 1));
        var file = await ScopedAsync<IReportService, MoneyJournal>(s => s.GetMoneyLinesAsync(null, Today, Today));
        file.Lines.Select(l => (l.Kind, l.Amount.Amount)).ShouldBe([(ClientAccountEntryKind.VisitPayment, 20m), (ClientAccountEntryKind.VisitRefund, -7.50m)]);
        (await AccountAsync(s => s.GetAccountAsync(_clientId))).Owed.ShouldBeNull("nobody owes money that was given back to them");
    }

    [Fact]
    public async Task Refunds_together_never_exceed_what_was_paid_for_the_visit()
    {
        var visit = await PaidVisitAsync();
        foreach (var amount in new[] { 0m, -5m, 20.01m, 7.555m })
        {
            (await RefusalAsync(s => s.RefundVisitAsync(visit, amount, PaymentMethod.Cash, Reason, null))).ShouldBe(ClientAccountRefusal.RefundOutOfRange);
        }

        await RefundAsync(visit, 12m);
        (await RefusalAsync(s => s.RefundVisitAsync(visit, 8.01m, PaymentMethod.Cash, Reason, null))).ShouldBe(ClientAccountRefusal.RefundOutOfRange);
        (await RefundAsync(visit, 8m)).GiveBack.ShouldBeNull();
        (await RefusalAsync(s => s.RefundVisitAsync(visit, 0.01m, PaymentMethod.Cash, Reason, null))).ShouldBe(ClientAccountRefusal.NothingToGiveBack);
        (await RefusalAsync(s => s.RefundVisitAsync(visit, 1m, PaymentMethod.Cash, "  ", null))).ShouldBe(ClientAccountRefusal.RefundReasonRequired);
        (await RefusalAsync(s => s.RefundVisitAsync(visit, 1m, PaymentChoice.Own(Guid.NewGuid()), Reason, null))).ShouldBe(ClientAccountRefusal.MethodNotOffered);
        (await RefusalAsync(s => s.RefundVisitAsync(Guid.NewGuid(), 1m, PaymentMethod.Cash, Reason, null))).ShouldBe(ClientAccountRefusal.NotFound);
        (await RefusalAsync(s => s.RefundVisitAsync(visit, 1m, PaymentMethod.Cash, Reason, null), _polish.Id)).ShouldBe(ClientAccountRefusal.NotFound);
        (await ReportAsync()).UnpaidCount.ShouldBe(0, "all of it went back and the visit is still paid");
    }

    [Fact]
    public async Task A_voucher_is_not_money_taken_for_the_visit_and_a_deposit_that_paid_for_it_is()
    {
        var visit = await VisitAsync(AppointmentStatus.Arrived);
        await AccountAsync(s => s.RecordDepositAsync(visit, 4m, PaymentMethod.BankTransfer, null));
        await UseVoucherAsync(visit, 6m);
        await AccountAsync(s => s.PayPartAsync(visit, 3m, PaymentMethod.Cash, null));
        (await BillAsync(visit)).GiveBack.ShouldBeNull("the bill is not settled");

        var bill = await PayAsync(visit);

        (bill.Payment?.Amount.Amount, bill.GiveBack?.Amount, bill.DepositCanReturn).ShouldBe((7m, 14m, false), "£7, the £3 part and the £4 deposit, without the £6 voucher");
    }

    [Fact]
    public async Task A_visit_its_deposit_paid_for_is_refunded_and_is_not_unpaid_afterwards()
    {
        var visit = await VisitAsync(AppointmentStatus.Arrived);
        await AccountAsync(s => s.RecordDepositAsync(visit, 20m, PaymentMethod.Cash, null));
        (await BillAsync(visit)).GiveBack.ShouldBeNull("until the visit is completed the deposit goes back as a deposit");
        await SetStatusAsync(visit, AppointmentStatus.Completed);

        var bill = await RefundAsync(visit, 5m);

        (bill.Outstanding.Amount, bill.HasSomethingToPay, bill.GiveBack?.Amount).ShouldBe((0m, false, 15m));
        (await ReportAsync()).UnpaidCount.ShouldBe(0);
        (await RefusalAsync(s => s.PayBillAsync(visit, PaymentMethod.Cash, [], null))).ShouldBe(ClientAccountRefusal.NothingToPay);
        (await RefusalAsync(s => s.ReturnDepositAsync(visit, PaymentMethod.Cash, null))).ShouldBe(ClientAccountRefusal.DepositUsedOnPaidBill);
    }

    [Fact]
    public async Task A_deposit_that_can_still_be_returned_is_not_offered_twice()
    {
        var visit = await PaidVisitAsync();
        await AskForDepositAsync(visit, 5m);
        await OnlineDepositAsync(visit, 5m);

        var bill = await BillAsync(visit);
        (bill.GiveBack?.Amount, bill.DepositCanReturn).ShouldBe((20m, true));

        await RefundAsync(visit, 20m);
        (await AccountAsync(s => s.ReturnDepositAsync(visit, PaymentMethod.Cash, null))).IsHeld.ShouldBeFalse();
        (await BillAsync(visit)).GiveBack.ShouldBeNull();
        (await ReportAsync()).Takings.Total.Amount.ShouldBe(0m);
    }

    [Fact]
    public async Task An_online_deposit_that_made_more_than_the_price_can_be_given_back()
    {
        // £15 at the desk while the client's card was charged £10 (ADR 0165): £25 for a £20 cut.
        var visit = await VisitAsync(AppointmentStatus.Arrived);
        await AskForDepositAsync(visit, 10m);
        await AccountAsync(s => s.PayPartAsync(visit, 15m, PaymentMethod.Cash, null));
        await OnlineDepositAsync(visit, 10m);
        await SetStatusAsync(visit, AppointmentStatus.Completed);

        (await BillAsync(visit)).GiveBack?.Amount.ShouldBe(25m);
        (await RefundAsync(visit, 5m)).Outstanding.Amount.ShouldBe(0m);
        (await ReportAsync()).Takings.Total.Amount.ShouldBe(20m);
    }

    [Fact]
    public async Task A_visit_not_paid_yet_is_not_refunded()
    {
        var arrived = await VisitAsync(AppointmentStatus.Arrived);
        await AccountAsync(s => s.PayPartAsync(arrived, 8m, PaymentMethod.Cash, null));
        (await RefusalAsync(s => s.RefundVisitAsync(arrived, 1m, PaymentMethod.Cash, Reason, null))).ShouldBe(ClientAccountRefusal.NothingToGiveBack);

        await SetStatusAsync(arrived, AppointmentStatus.Completed);
        (await RefusalAsync(s => s.RefundVisitAsync(arrived, 1m, PaymentMethod.Cash, Reason, null))).ShouldBe(ClientAccountRefusal.NothingToGiveBack, "£12 is still to pay");
    }

    [Theory]
    [InlineData(AppointmentStatus.CancelledByClient)]
    [InlineData(AppointmentStatus.CancelledBySalon)]
    [InlineData(AppointmentStatus.NoShow)]
    public async Task A_part_paid_for_a_visit_that_did_not_take_place_goes_back_and_the_desk_is_led_there(AppointmentStatus status)
    {
        var visit = await VisitAsync(AppointmentStatus.Arrived);
        await AccountAsync(s => s.PayPartAsync(visit, 8m, PaymentMethod.Cash, null));
        await SetStatusAsync(visit, status);
        using var desk = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Receptionist);

        // The visit's card, its fee page and the client's card all lead to the bill.
        var link = $"href=\"{CheckoutPath(visit)}\"";
        var card = await GetAsync(desk, $"/admin/appointments/calendar/{visit}");
        card.ShouldContain("£8.00 was paid for this visit and can still be given back.");
        card.ShouldContain(link);
        var fee = await GetAsync(desk, $"/admin/payments/fees/{visit}");
        fee.ShouldContain("data-testid=\"fee-give-back\"");
        fee.ShouldContain(link);
        (await GetAsync(desk, $"/admin/clients/{_clientId}")).ShouldContain(link);

        var page = await GetAsync(desk, CheckoutPath(visit));
        page.ShouldContain("At most £8.00.");
        page.ShouldNotContain("The visit stays paid.");
        page.ShouldNotContain("data-testid=\"bill-outstanding\"", Case.Sensitive, "nobody owes the rest of a cancelled visit");
        await PostAsync(desk, CheckoutPath(visit) + "/refund", page, ("amount", "8"), ("method", "Cash"), ("reason", Reason));

        (await GetAsync(desk, CheckoutPath(visit))).ShouldContain("£8.00 given back has been recorded.");
        (await GetAsync(desk, $"/admin/appointments/calendar/{visit}")).ShouldNotContain("data-testid=\"card-give-back\"");
        (await GetAsync(desk, $"/admin/payments/fees/{visit}")).ShouldNotContain("data-testid=\"fee-give-back\"");
        (await ReportAsync()).Takings.Total.Amount.ShouldBe(0m);
    }

    [Fact]
    public async Task Six_refunds_at_the_same_moment_give_back_no_more_than_was_paid()
    {
        var visit = await PaidVisitAsync();

        var given = await Task.WhenAll(Enumerable.Range(0, 6).Select(async _ =>
        {
            try
            {
                await RefundAsync(visit, 15m);
                return true;
            }
            catch (ClientAccountException ex) when (ex.Refusal == ClientAccountRefusal.RefundOutOfRange)
            {
                return false;
            }
        }));

        given.Count(g => g).ShouldBe(1);
        (await RefundsAsync()).ShouldHaveSingleItem().Amount.ShouldBe(15m);
    }

    [Fact]
    public async Task The_same_form_sent_twice_is_one_refund_also_at_the_same_moment()
    {
        var visit = await PaidVisitAsync();
        var form = Guid.CreateVersion7();

        await AccountAsync(s => s.RefundVisitAsync(visit, 5m, PaymentMethod.Cash, Reason, null, form));
        var again = await AccountAsync(s => s.RefundVisitAsync(visit, 5m, PaymentMethod.Cash, Reason, null, form));
        again.GiveBack?.Amount.ShouldBe(15m);
        (await RefundsAsync()).ShouldHaveSingleItem().Id.ShouldBe(form);

        var second = Guid.CreateVersion7();
        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => AccountAsync(s => s.RefundVisitAsync(visit, 2m, PaymentMethod.Cash, Reason, null, second))));
        (await RefundsAsync()).Select(r => r.Amount).ShouldBe([5m, 2m]);

        // The id of another visit's line, or of a line that is no refund, is not a form of ours.
        var other = await PaidVisitAsync();
        (await RefusalAsync(s => s.RefundVisitAsync(other, 5m, PaymentMethod.Cash, Reason, null, form))).ShouldBe(ClientAccountRefusal.AlreadyBeingRecorded);
        var payment = (await EntriesAsync()).First(e => e.Kind == ClientAccountEntryKind.VisitPayment && e.AppointmentId == other).Id;
        (await RefusalAsync(s => s.RefundVisitAsync(other, 5m, PaymentMethod.Cash, Reason, null, payment))).ShouldBe(ClientAccountRefusal.AlreadyBeingRecorded);
    }

    [Fact]
    public async Task Money_given_back_for_a_visit_of_last_week_counts_today()
    {
        var visit = await PaidVisitAsync();
        var lastWeek = Now - Duration.FromDays(7);
        await using (var scope = factory.CreateTenantScope(_studio.Id))
        {
            var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
            await db.ClientAccountEntries.ExecuteUpdateAsync(s => s.SetProperty(e => e.At, lastWeek));
            await db.Appointments.ExecuteUpdateAsync(s => s.SetProperty(a => a.Start, lastWeek).SetProperty(a => a.End, lastWeek + Duration.FromMinutes(30)));
        }

        await RefundAsync(visit, 6m);

        (await ScopedAsync<ICashUpService, CashDay>(s => s.GetDayAsync(Today.PlusDays(-7)))).Takings.Amount.ShouldBe(20m);
        (await ScopedAsync<ICashUpService, CashDay>(s => s.GetDayAsync(null))).Takings.Amount.ShouldBe(-6m);
        (await ReportAsync()).Takings.Total.Amount.ShouldBe(-6m);
        (await ScopedAsync<IReportService, SalonReport>(s => s.GetAsync(null, Today.PlusDays(-7), Today.PlusDays(-7)))).UnpaidCount.ShouldBe(0);
    }

    [Fact]
    public async Task A_refund_recorded_under_the_wrong_method_is_put_right()
    {
        var visit = await PaidVisitAsync();
        await RefundAsync(visit, 5m);
        var line = (await RefundsAsync()).ShouldHaveSingleItem();

        (await ScopedAsync<IMethodCorrectionService, MethodCorrectionResult>(s => s.CorrectAsync(line.Id, PaymentMethod.CardAtSalonTerminal, null))).Outcome.ShouldBe(MethodCorrectionOutcome.Corrected);

        var till = await ScopedAsync<ICashUpService, CashDay>(s => s.GetDayAsync(null));
        till.Totals.Where(t => t.Amount.Amount != 0m).Select(t => (t.Method, t.Amount.Amount)).ShouldBe([(PaymentMethod.CardAtSalonTerminal, 15m)]);
        var bill = await BillAsync(visit);
        bill.Refunds.ShouldHaveSingleItem().Method.ShouldBe(PaymentMethod.CardAtSalonTerminal);
        bill.GiveBack?.Amount.ShouldBe(15m, "a correction is not another refund");
    }

    [Fact]
    public async Task The_receipt_and_its_email_say_what_went_back_and_what_was_paid_in_the_end_but_not_why()
    {
        var visit = await PaidVisitAsync();
        using var desk = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Receptionist);
        (await GetAsync(desk, $"/admin/payments/receipt/{visit}")).ShouldNotContain("data-testid=\"receipt-net\"");
        await RefundAsync(visit, 5m);

        var page = await GetAsync(desk, $"/admin/payments/receipt/{visit}");

        page.ShouldContain("data-testid=\"receipt-total\">£20.00<");
        page.ShouldContain("data-testid=\"receipt-refund\">Given back on ");
        page.ShouldContain("data-testid=\"receipt-net\">£15.00<");
        page.ShouldNotContain(Reason);
        await PostAsync(desk, $"/admin/payments/receipt/{visit}/email", page);
        var text = factory.Emails.Messages.ShouldHaveSingleItem().TextBody.ShouldNotBeNull();
        text.ShouldContain(": Cash — −£5.00\nPaid in the end: £15.00");
        text.ShouldNotContain(Reason);
    }

    [Fact]
    public async Task The_clients_copy_lists_it_a_merge_moves_it_and_erasing_keeps_the_salons_books()
    {
        var visit = await PaidVisitAsync();
        await RefundAsync(visit, 5m);
        var kept = await VisitSeed.ClientAsync(factory, _studio.Id, "Olivia", "Browne");

        await using (var scope = factory.CreateTenantScope(_studio.Id))
        {
            await scope.ServiceProvider.GetRequiredService<IClientService>().MergeAsync(kept, _clientId, null);
        }

        var copy = (await ScopedAsync<IClientDataService, ClientDataCopy?>(s => s.GetCopyAsync(kept, null))).ShouldNotBeNull();
        copy.Money.Select(m => (m.Kind, m.Amount.Amount, m.Note)).ShouldBe([(ClientAccountEntryKind.VisitPayment, 20m, null), (ClientAccountEntryKind.VisitRefund, 5m, Reason)]);
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        (await GetAsync(owner, $"/admin/clients/{kept}/data")).ShouldContain("Given back for a visit");

        (await ScopedAsync<IClientDataService, ErasureResult>(s => s.EraseAsync(kept, null))).Outcome.ShouldBe(ErasureOutcome.Erased);
        (await ReportAsync()).Takings.Total.Amount.ShouldBe(15m);
        (await RefundsAsync()).ShouldHaveSingleItem().Note.ShouldBe(Reason, "notes on lines of money stay, as a waiver's reason does (ADR 0062)");
    }

    [Fact]
    public async Task A_no_show_whose_money_went_back_cannot_be_undone()
    {
        var visit = await VisitAsync(AppointmentStatus.Arrived);
        await AccountAsync(s => s.PayPartAsync(visit, 8m, PaymentMethod.Cash, null));
        await SetStatusAsync(visit, AppointmentStatus.Confirmed);
        await ScopedAsync<IBookingService, Appointment>(s => s.MarkNoShowAsync(visit));
        (await ScopedAsync<INoShowService, NoShowUndo?>(s => s.FindUndoAsync(visit))).ShouldNotBeNull().Refusal.ShouldBeNull();

        await RefundAsync(visit, 8m);

        (await Should.ThrowAsync<NoShowUndoRefusedException>(() => ScopedAsync<INoShowService, NoShowUndone>(s => s.UndoAsync(visit, null)))).Refusal.ShouldBe(NoShowUndoRefusal.MoneyGivenBack);
    }

    [Fact]
    public async Task The_commission_of_the_visit_stays_as_it_was()
    {
        await using (var scope = factory.CreateTenantScope(_studio.Id))
        {
            await scope.ServiceProvider.GetRequiredService<SalonDbContext>().StaffMembers.ExecuteUpdateAsync(s => s.SetProperty(m => m.ServiceCommissionPercent, 40m));
        }

        var visit = await PaidVisitAsync();
        await RefundAsync(visit, 20m);

        (await ReportAsync()).Staff.ShouldHaveSingleItem().Commission?.Amount.ShouldBe(8m);
    }

    [Fact]
    public async Task The_desk_gives_money_back_on_the_bill_and_reads_why_when_it_cannot()
    {
        var visit = await VisitAsync(AppointmentStatus.Arrived);
        using var desk = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Receptionist);
        (await GetAsync(desk, CheckoutPath(visit))).ShouldNotContain("data-testid=\"refund-step\"", Case.Sensitive, "nothing is paid yet");
        await PayAsync(visit);
        var page = await GetAsync(desk, CheckoutPath(visit));
        page.ShouldContain("<details class=\"panel\" data-testid=\"refund-step\">");
        page.ShouldContain("At most £20.00.");
        page.ShouldContain("then record it here. The visit stays paid.");
        page.ShouldContain("Do not write anything about health.");

        (string Problem, (string, string)[] Fields)[] wrong =
        [
            ("Enter an amount above zero and no more than can still be given back for this visit.", [("amount", "20.01"), ("method", "Cash"), ("reason", Reason)]),
            ("Enter the amount and choose how the money goes back.", [("amount", "a few"), ("method", "Cash"), ("reason", Reason)]),
            ("Enter the amount and choose how the money goes back.", [("amount", "5"), ("reason", Reason)]),
            ("Say why the money goes back.", [("amount", "5"), ("method", "Cash"), ("reason", " ")]),
            ("The reason can have at most 500 characters.", [("amount", "5"), ("method", "Cash"), ("reason", new string('x', 501))]),
        ];
        foreach (var (problem, fields) in wrong)
        {
            (await PostAsync(desk, CheckoutPath(visit) + "/refund", page, fields)).StatusCode.ShouldBe(HttpStatusCode.Redirect);
            (await GetAsync(desk, CheckoutPath(visit))).ShouldContain(problem);
        }

        (await RefundsAsync()).ShouldBeEmpty();
        var done = await PostAsync(desk, CheckoutPath(visit) + "/refund", page, ("amount", "5"), ("method", "Cash"), ("reason", Reason), ("refund", Guid.CreateVersion7().ToString()));
        done.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe(CheckoutPath(visit));
        var after = await GetAsync(desk, CheckoutPath(visit));
        after.ShouldContain("£5.00 given back has been recorded.");
        after.ShouldContain("data-testid=\"bill-refund-method\">Given back: Cash<");
        after.ShouldContain($"data-testid=\"bill-refund-reason\">{Reason}<");
        after.ShouldContain("data-testid=\"bill-outstanding\">£0.00<");
        after.ShouldContain("This bill is paid.");
        after.ShouldContain("At most £15.00.");
        (await GetAsync(desk, "/admin/payments/cash-up")).ShouldContain("Given back for a visit");
    }

    [Fact]
    public async Task Only_the_logins_that_take_money_give_it_back_and_another_salon_has_no_such_visit()
    {
        var visit = await PaidVisitAsync();
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        var bill = await GetAsync(owner, CheckoutPath(visit));
        (string, string)[] fields = [("amount", "5"), ("method", "Cash"), ("reason", Reason)];

        using var staff = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Staff);
        (await PostAsync(staff, CheckoutPath(visit) + "/refund", bill, fields)).Headers.Location.ShouldNotBeNull().AbsolutePath.ShouldBe("/account/denied");
        var noToken = await owner.PostAsync(new Uri(CheckoutPath(visit) + "/refund", UriKind.Relative), new FormUrlEncodedContent(fields.Select(f => new KeyValuePair<string, string>(f.Item1, f.Item2))));
        noToken.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var theirOwner = await factory.SignedInClientAsync(HostB, _polish.Id, Role.Owner);
        (await PostAsync(theirOwner, CheckoutPath(visit) + "/refund", await GetAsync(theirOwner, "/admin/payments/cash-up"), fields)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await RefundsAsync()).ShouldBeEmpty();
    }

    private static string CheckoutPath(Guid appointmentId) => $"/admin/payments/checkout/{appointmentId}";

    /// <summary>A visit today, each a little earlier than the last so no two overlap.</summary>
    private Task<Guid> VisitAsync(AppointmentStatus status)
        => VisitSeed.AppointmentAsync(factory, _studio.Id, _clientId, _staffId, _serviceId, Now - Duration.FromMinutes(35 * ++_visits), status);

    private async Task<Guid> PaidVisitAsync()
    {
        var visit = await VisitAsync(AppointmentStatus.Arrived);
        await PayAsync(visit);
        return visit;
    }

    /// <summary>The checkout as the desk runs it: what is left by card, and the visit is completed.</summary>
    private async Task<VisitBill> PayAsync(Guid visit)
    {
        await AccountAsync(s => s.PayBillAsync(visit, PaymentMethod.CardAtSalonTerminal, [], null));
        await ScopedAsync<IBookingService, Appointment>(s => s.CompleteAsync(visit));
        return await BillAsync(visit);
    }

    private Task<VisitBill> RefundAsync(Guid visit, decimal amount) => AccountAsync(s => s.RefundVisitAsync(visit, amount, PaymentMethod.Cash, Reason, null));

    private async Task<VisitBill> BillAsync(Guid visit) => (await AccountAsync(s => s.GetBillAsync(visit))).ShouldNotBeNull();

    private async Task UseVoucherAsync(Guid visit, decimal amount)
    {
        var voucher = await ScopedAsync<IGiftVoucherService, VoucherSummary>(s => s.SellAsync(amount, PaymentMethod.Cash, null, null, null));
        await ScopedAsync<IGiftVoucherService, VoucherApplied>(s => s.ApplyAsync(visit, voucher.Code, null));
    }

    private async Task AskForDepositAsync(Guid visit, decimal amount)
    {
        await using var scope = factory.CreateTenantScope(_studio.Id);
        await scope.ServiceProvider.GetRequiredService<SalonDbContext>().Appointments.Where(a => a.Id == visit).ExecuteUpdateAsync(s => s.SetProperty(a => a.DepositAmount, amount));
    }

    private async Task OnlineDepositAsync(Guid visit, decimal amount)
        => (await AccountAsync(s => s.RecordOnlineDepositAsync(new OnlineDepositPayment(_studio.Id, visit, new Money(amount, "GBP"), "Payments.Stripe", "cs_test_over")))).ShouldBe(OnlineDepositOutcome.Recorded);

    private async Task SetStatusAsync(Guid appointmentId, AppointmentStatus status)
    {
        await using var scope = factory.CreateTenantScope(_studio.Id);
        await scope.ServiceProvider.GetRequiredService<SalonDbContext>().Appointments.Where(a => a.Id == appointmentId).ExecuteUpdateAsync(s => s.SetProperty(a => a.Status, status));
    }

    private Task<SalonReport> ReportAsync() => ScopedAsync<IReportService, SalonReport>(s => s.GetAsync(null, Today, Today));

    private Task<T> AccountAsync<T>(Func<IClientAccountService, Task<T>> act) => ScopedAsync(act);

    private async Task<ClientAccountRefusal> RefusalAsync<T>(Func<IClientAccountService, Task<T>> act, Guid? tenantId = null)
        => (await Should.ThrowAsync<ClientAccountException>(() => ScopedAsync(act, tenantId))).Refusal;

    private async Task<T> ScopedAsync<TService, T>(Func<TService, Task<T>> act, Guid? tenantId = null)
        where TService : notnull
    {
        await using var scope = factory.CreateTenantScope(tenantId ?? _studio.Id);
        return await act(scope.ServiceProvider.GetRequiredService<TService>());
    }

    private async Task<List<ClientAccountEntry>> EntriesAsync()
    {
        await using var scope = factory.CreateTenantScope(_studio.Id);
        return await scope.ServiceProvider.GetRequiredService<SalonDbContext>().ClientAccountEntries.AsNoTracking().OrderBy(e => e.At).ThenBy(e => e.Id).ToListAsync();
    }

    private async Task<List<ClientAccountEntry>> RefundsAsync() => [.. (await EntriesAsync()).Where(e => e.Kind == ClientAccountEntryKind.VisitRefund)];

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