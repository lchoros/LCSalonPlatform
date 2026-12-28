using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using NodaTime.Text;
using Salon.Core.Appointments;
using Salon.Core.Clients;
using Salon.Core.Identity;
using Salon.Core.Payments;
using Salon.Core.Settings;
using Salon.Core.Staff;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Services.Appointments;
using Salon.Services.Payments;
using Salon.Services.Settings;
using Salon.Tests.Integration.Clients;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Appointments;

/// <summary>
/// A no-show asks first and can be undone on the day it was marked (ADR 0161), as the desk uses it: what the question
/// says about the fee and the deposit, where the undo is offered, what it does to the visit, its history and the
/// client's account, and every case it refuses.
/// </summary>
[Collection(SharedDatabase.Name)]
public class UndoNoShowTests(SalonWebApplicationFactory factory) : IAsyncLifetime
{
    private const string HostA = "studio-20.localhost";
    private const string HostB = "salon-pl.localhost";
    private const string OutcomePath = "/admin/appointments/without-outcome";
    private static readonly DateTimeZone London = DateTimeZoneProviders.Tzdb["Europe/London"];

    private static readonly Instant Now = SystemClock.Instance.GetCurrentInstant();

    private Tenant _studio = null!;
    private Tenant _polish = null!;
    private Guid _staffId;
    private Guid _serviceId;
    private Guid _clientId;

    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        _studio = await factory.CreateTenantAsync("studio-20", name: "Studio 20");
        _polish = await factory.CreateTenantAsync("salon-pl", "pl-PL", "PLN", "Salon PL");
        (_staffId, _serviceId) = await VisitSeed.SalonAsync(factory, _studio.Id);
        _clientId = await VisitSeed.ClientAsync(factory, _studio.Id, "Olivia", "Brown", "+447700900123");
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task The_day_list_and_the_card_ask_before_a_visit_is_marked_as_a_no_show()
    {
        var visit = await VisitAsync(Now + Duration.FromMinutes(5), AppointmentStatus.Booked);
        using var client = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Receptionist);

        foreach (var html in new[] { await GetAsync(client, DayPath(visit)), await GetAsync(client, CardPath(visit)) })
        {
            html.ShouldContain("data-testid=\"confirm-no-show\"");
            html.ShouldContain("Mark this visit as a no-show?");
            html.ShouldContain("Its time becomes free.");
            html.ShouldContain("The client is not told. You can undo this until the end of today.");
            html.ShouldContain("Yes, mark as a no-show");
            html.ShouldNotContain("data-testid=\"no-show-fee\"", Case.Sensitive, "the salon has no fee");
            html.ShouldNotContain("data-testid=\"no-show-deposit\"", Case.Sensitive, "no deposit is held");
            Count(html, $"action=\"/admin/appointments/{visit.Id}/no-show\"").ShouldBe(1, "only the button under the question posts");
        }

        (await StatusAsync(visit.Id)).ShouldBe(AppointmentStatus.Booked, "looking at the question changes nothing");
    }

    [Fact]
    public async Task The_question_says_what_happens_to_the_fee_and_the_deposit()
    {
        await SavePolicyAsync(noShowPercent: 50);
        var plain = await VisitAsync(Now - Duration.FromHours(1), AppointmentStatus.Booked);
        var withDeposit = await VisitAsync(Now - Duration.FromHours(2), AppointmentStatus.Confirmed);
        await AddLineAsync(withDeposit.Id, ClientAccountEntryKind.DepositPaid, 4m);
        var covered = await VisitAsync(Now - Duration.FromHours(3), AppointmentStatus.Booked);
        await AddLineAsync(covered.Id, ClientAccountEntryKind.DepositPaid, 15m);
        var returned = await VisitAsync(Now - Duration.FromHours(4), AppointmentStatus.Booked);
        var deposit = await AddLineAsync(returned.Id, ClientAccountEntryKind.DepositPaid, 4m);
        await AddLineAsync(returned.Id, ClientAccountEntryKind.DepositReturned, 4m, deposit);
        using var client = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);

        var plainCard = await GetAsync(client, CardPath(plain));
        plainCard.ShouldContain("The next page offers a no-show fee of £10.00. Nothing is added until you say so there.");
        plainCard.ShouldNotContain("data-testid=\"no-show-deposit\"");

        var depositCard = await GetAsync(client, CardPath(withDeposit));
        depositCard.ShouldContain("The salon keeps the £4.00 deposit unless you return it.");
        depositCard.ShouldContain("The next page offers a no-show fee of £6.00.", Case.Sensitive, "the deposit counts toward the fee (ADR 0023)");

        var coveredCard = await GetAsync(client, CardPath(covered));
        coveredCard.ShouldContain("The salon keeps the £15.00 deposit unless you return it.");
        coveredCard.ShouldNotContain("data-testid=\"no-show-fee\"", Case.Sensitive, "nothing is left to add");

        var returnedCard = await GetAsync(client, CardPath(returned));
        returnedCard.ShouldNotContain("data-testid=\"no-show-deposit\"");
        returnedCard.ShouldContain("a no-show fee of £10.00");
    }

    [Fact]
    public async Task Did_not_come_asks_first_in_the_list_of_forgotten_visits_and_leads_back_to_the_visit()
    {
        var visit = await VisitAsync(Now - Duration.FromDays(2), AppointmentStatus.Confirmed);
        using var client = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);

        var list = await GetAsync(client, OutcomePath);

        list.ShouldContain("data-testid=\"confirm-did-not-come\"");
        list.ShouldContain("Mark this visit as a no-show?");
        list.ShouldNotContain("Its time becomes free.", Case.Sensitive, "the time has passed");
        list.ShouldNotContain("data-testid=\"confirm-came\"", Case.Sensitive, "only the no-show asks");
        list.ShouldNotContain("data-testid=\"marked-visit\"");

        await PostAsync(client, $"{OutcomePath}/{visit.Id}/did-not-come", list);
        var after = await GetAsync(client, OutcomePath);
        after.ShouldContain("data-testid=\"marked-visit\"");
        after.ShouldContain($"href=\"{CardPath(visit)}\"");

        // Marked today although the visit was days ago: today is the day it can be undone.
        await UndoAsync(client, visit);
        (await StatusAsync(visit.Id)).ShouldBe(AppointmentStatus.Confirmed);
        (await GetAsync(client, OutcomePath)).ShouldContain(visit.Id.ToString(), Case.Sensitive, "it needs an outcome again");
    }

    [Fact]
    public async Task Undoing_returns_the_visit_to_the_status_it_had_and_the_history_says_who_did_it()
    {
        var visit = await VisitAsync(Now - Duration.FromMinutes(5), AppointmentStatus.Confirmed);
        using var client = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Receptionist);
        await MarkAsync(client, visit);

        var day = await GetAsync(client, DayPath(visit));
        day.ShouldContain("data-testid=\"no-show-visit\"");
        day.ShouldContain("data-testid=\"confirm-undo-no-show\"");
        day.ShouldContain("Undo this no-show? The visit is marked Confirmed again.");
        day.ShouldNotContain("data-testid=\"undo-no-show-fee\"");
        (await GetAsync(client, CardPath(visit))).ShouldContain("data-testid=\"confirm-undo-no-show\"");
        (await GetAsync(client, $"/admin/clients/{_clientId}")).ShouldContain("data-testid=\"no-shows\">1<");

        var undone = await UndoAsync(client, visit);

        undone.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        undone.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe(DayPath(visit));
        (await StatusAsync(visit.Id)).ShouldBe(AppointmentStatus.Confirmed);
        var after = await GetAsync(client, DayPath(visit));
        after.ShouldContain("The no-show is undone. The visit is marked Confirmed again.");
        after.ShouldContain("data-testid=\"appointment\" data-status=\"Confirmed\"");
        after.ShouldNotContain("data-testid=\"no-show-visit\"");
        var last = (await HistoryAsync(visit.Id))[^1];
        (last.From, last.To).ShouldBe((AppointmentStatus.NoShow, AppointmentStatus.Confirmed));
        last.ByUserId.ShouldNotBeNull();
        var card = await GetAsync(client, CardPath(visit));
        card.ShouldContain("data-testid=\"history-line\" data-kind=\"NoShowUndone\"");
        card.ShouldContain("No-show undone by receptionist@studio-20.localhost");
        (await GetAsync(client, $"/admin/clients/{_clientId}")).ShouldContain("data-testid=\"no-shows\">0<", Case.Sensitive, "the counts read the visit as it is");
        (await EntriesAsync()).ShouldBeEmpty("no money was involved, so no line is written");

        // It is an ordinary visit again: marking it once more works, and so does undoing it once more.
        await MarkAsync(client, visit);
        await UndoAsync(client, visit);
        (await StatusAsync(visit.Id)).ShouldBe(AppointmentStatus.Confirmed);
        (await HistoryAsync(visit.Id)).Count(h => h.From == AppointmentStatus.NoShow).ShouldBe(2);
    }

    [Fact]
    public async Task An_unpaid_fee_is_waived_by_a_new_line_and_its_own_line_stays_as_it_was()
    {
        await SavePolicyAsync(noShowPercent: 100);
        var visit = await VisitAsync(Now - Duration.FromHours(1), AppointmentStatus.Booked);
        using var client = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Receptionist);
        await MarkAsync(client, visit);
        await PostAsync(client, FeePath(visit), await GetAsync(client, FeePath(visit)), new() { ["amount"] = "12.50" });
        var fee = (await EntriesAsync()).ShouldHaveSingleItem();
        (await GetAsync(client, FeePath(visit))).ShouldContain($"href=\"{CardPath(visit)}\"", Case.Sensitive, "the fee page leads to where it can be undone");
        (await GetAsync(client, CardPath(visit))).ShouldContain("The unpaid fee of £12.50 is waived, and no other fee can be added for this visit.");

        await UndoAsync(client, visit);

        (await StatusAsync(visit.Id)).ShouldBe(AppointmentStatus.Booked);
        var lines = await EntriesAsync();
        lines.Count.ShouldBe(2);
        lines[0].ShouldBeEquivalentTo(fee, "a line of the account is never edited");
        lines[1].Kind.ShouldBe(ClientAccountEntryKind.FeeWaived);
        lines[1].Amount.ShouldBe(12.50m);
        lines[1].RelatedEntryId.ShouldBe(fee.Id);
        lines[1].Note.ShouldBe("The no-show was undone.");
        lines[1].ByUserId.ShouldNotBeNull();
        (await GetAsync(client, DayPath(visit))).ShouldContain("The no-show is undone. The visit is marked Booked again. The unpaid fee was waived.");
        (await GetAsync(client, $"/admin/clients/{_clientId}")).ShouldNotContain("data-testid=\"client-owes\"");
    }

    [Fact]
    public async Task A_paid_fee_stops_the_undo_and_nothing_changes()
    {
        await SavePolicyAsync(noShowPercent: 100);
        var visit = await VisitAsync(Now - Duration.FromHours(1), AppointmentStatus.Booked);
        using var client = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        await MarkAsync(client, visit);
        var offered = await GetAsync(client, CardPath(visit));
        await PostAsync(client, FeePath(visit), await GetAsync(client, FeePath(visit)));
        await PostAsync(client, FeePath(visit) + "/paid", await GetAsync(client, FeePath(visit)), new() { ["method"] = "Cash" });

        var card = await GetAsync(client, CardPath(visit));
        card.ShouldNotContain("data-testid=\"confirm-undo-no-show\"");
        card.ShouldContain("The client has paid the no-show fee, so this no-show cannot be undone.");

        // A page left open from before the payment.
        var refused = await PostAsync(client, UndoPath(visit), offered);

        refused.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        var day = await GetAsync(client, refused.Headers.Location.ShouldNotBeNull().OriginalString);
        day.ShouldContain("data-testid=\"error\"");
        day.ShouldContain("The client has paid the no-show fee, so this no-show cannot be undone.");
        (await StatusAsync(visit.Id)).ShouldBe(AppointmentStatus.NoShow);
        (await EntriesAsync()).Select(e => e.Kind).ShouldBe([ClientAccountEntryKind.NoShowFee, ClientAccountEntryKind.FeePayment]);
    }

    [Fact]
    public async Task A_fee_already_waived_and_a_deposit_held_need_no_line_of_their_own()
    {
        await SavePolicyAsync(noShowPercent: 100);
        var visit = await VisitAsync(Now - Duration.FromHours(1), AppointmentStatus.Booked);
        await AddLineAsync(visit.Id, ClientAccountEntryKind.DepositPaid, 5m);
        using var client = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        await MarkAsync(client, visit);
        await PostAsync(client, FeePath(visit), await GetAsync(client, FeePath(visit)));
        await PostAsync(client, FeePath(visit) + "/waive", await GetAsync(client, FeePath(visit)), new() { ["reason"] = "Her train was late" });

        await UndoAsync(client, visit);

        (await StatusAsync(visit.Id)).ShouldBe(AppointmentStatus.Booked);
        (await EntriesAsync()).Select(e => e.Kind).ShouldBe([ClientAccountEntryKind.DepositPaid, ClientAccountEntryKind.NoShowFee, ClientAccountEntryKind.FeeWaived]);
        (await GetAsync(client, CardPath(visit))).ShouldContain("data-testid=\"card-deposit-received\"", Case.Sensitive, "the deposit counts toward the bill again");
    }

    [Fact]
    public async Task A_time_somebody_else_has_booked_meanwhile_stops_the_undo_and_the_fee_stays_owed()
    {
        await SavePolicyAsync(noShowPercent: 100);
        var visit = await VisitAsync(Now - Duration.FromHours(1), AppointmentStatus.Booked);
        using var client = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        await MarkAsync(client, visit);
        await PostAsync(client, FeePath(visit), await GetAsync(client, FeePath(visit)));
        var other = await VisitSeed.ClientAsync(factory, _studio.Id, "Ella", "Green");
        await VisitSeed.AppointmentAsync(factory, _studio.Id, other, _staffId, _serviceId, visit.Start + Duration.FromMinutes(15), AppointmentStatus.Booked);

        var refused = await UndoAsync(client, visit);

        refused.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await GetAsync(client, DayPath(visit))).ShouldContain("Somebody else is booked at that time now, so this no-show cannot be undone. Book the client a new time.");
        (await StatusAsync(visit.Id)).ShouldBe(AppointmentStatus.NoShow);
        (await HistoryAsync(visit.Id))[^1].To.ShouldBe(AppointmentStatus.NoShow);
        (await EntriesAsync()).ShouldHaveSingleItem().Kind.ShouldBe(ClientAccountEntryKind.NoShowFee, "the waiver goes with the undo or not at all");
    }

    [Fact]
    public async Task A_fee_added_on_another_screen_while_the_no_show_is_being_undone_waits_and_is_refused()
    {
        await SavePolicyAsync(noShowPercent: 100);
        var visit = await VisitAsync(Now - Duration.FromHours(1), AppointmentStatus.Booked);
        using var client = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        await MarkAsync(client, visit);
        await using var undoing = factory.CreateTenantScope(_studio.Id);
        await using var transaction = await undoing.ServiceProvider.GetRequiredService<SalonDbContext>().Database.BeginTransactionAsync();
        await undoing.ServiceProvider.GetRequiredService<INoShowService>().UndoAsync(visit.Id, null);

        await using var charging = factory.CreateTenantScope(_studio.Id);
        var charge = charging.ServiceProvider.GetRequiredService<IClientAccountService>().ChargeFeeAsync(visit.Id, null, null);
        await Task.WhenAny(charge, Task.Delay(TimeSpan.FromMilliseconds(500)));
        charge.IsCompleted.ShouldBeFalse("it waits for the undo to finish");
        await transaction.CommitAsync();

        (await Should.ThrowAsync<ClientAccountException>(() => charge)).Refusal.ShouldBe(ClientAccountRefusal.NoFeeUnderPolicy);
        (await StatusAsync(visit.Id)).ShouldBe(AppointmentStatus.Booked);
        (await EntriesAsync()).ShouldBeEmpty();
    }

    [Fact]
    public async Task Without_a_transaction_of_the_callers_a_refused_undo_still_leaves_everything_as_it_was()
    {
        await SavePolicyAsync(noShowPercent: 100);
        var visit = await VisitAsync(Now - Duration.FromHours(1), AppointmentStatus.Booked);
        using var client = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        await MarkAsync(client, visit);
        await PostAsync(client, FeePath(visit), await GetAsync(client, FeePath(visit)));
        await VisitSeed.AppointmentAsync(factory, _studio.Id, _clientId, _staffId, _serviceId, visit.Start, AppointmentStatus.Booked);

        await using (var scope = factory.CreateTenantScope(_studio.Id))
        {
            (await Should.ThrowAsync<NoShowUndoRefusedException>(() => scope.ServiceProvider.GetRequiredService<INoShowService>().UndoAsync(visit.Id, null)))
                .Refusal.ShouldBe(NoShowUndoRefusal.TimeTaken);
        }

        (await EntriesAsync()).ShouldHaveSingleItem().Kind.ShouldBe(ClientAccountEntryKind.NoShowFee);
        (await StatusAsync(visit.Id)).ShouldBe(AppointmentStatus.NoShow);
    }

    [Fact]
    public async Task A_client_booked_again_with_somebody_else_at_that_time_is_said_and_not_refused()
    {
        var visit = await VisitAsync(Now - Duration.FromHours(1), AppointmentStatus.Booked);
        using var client = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        await MarkAsync(client, visit);
        var tom = new StaffMember { DisplayName = "Tom", CreatedAt = Now };
        await using (var scope = factory.CreateTenantScope(_studio.Id))
        {
            var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
            db.StaffMembers.Add(tom);
            await db.SaveChangesAsync();
        }

        await VisitSeed.AppointmentAsync(factory, _studio.Id, _clientId, tom.Id, _serviceId, visit.Start, AppointmentStatus.Booked);

        await UndoAsync(client, visit);

        (await StatusAsync(visit.Id)).ShouldBe(AppointmentStatus.Booked, "the desk may, as with any booking of its own (ADR 0135)");
        (await GetAsync(client, DayPath(visit))).ShouldContain("Olivia Brown is also booked for Cut with Tom");
    }

    [Fact]
    public async Task A_time_kept_for_a_waiting_client_stops_the_undo_until_it_is_let_go()
    {
        var visit = await VisitAsync(Now + Duration.FromHours(3), AppointmentStatus.Booked);
        using var client = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        await MarkAsync(client, visit);
        var offer = await KeepAsync(visit);

        await UndoAsync(client, visit);

        (await GetAsync(client, DayPath(visit))).ShouldContain("That time is kept for a client on the waiting list. Let it go first, then undo the no-show.");
        (await StatusAsync(visit.Id)).ShouldBe(AppointmentStatus.NoShow);

        await using (var scope = factory.CreateTenantScope(_studio.Id))
        {
            (await scope.ServiceProvider.GetRequiredService<IWaitlistOfferService>().ReleaseAsync(offer, null)).ShouldBeTrue();
        }

        await UndoAsync(client, visit);
        (await StatusAsync(visit.Id)).ShouldBe(AppointmentStatus.Booked);
    }

    [Fact]
    public async Task After_the_day_it_was_marked_a_no_show_stays()
    {
        // The seed marks the visit at its start, two days ago.
        var visit = await VisitAsync(Now - Duration.FromDays(2), AppointmentStatus.NoShow);
        using var client = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);

        (await GetAsync(client, DayPath(visit))).ShouldNotContain("data-testid=\"no-show-visit\"", Case.Sensitive, "the day list offers only what can still be undone");
        var card = await GetAsync(client, CardPath(visit));
        card.ShouldNotContain("data-testid=\"confirm-undo-no-show\"");
        card.ShouldContain("A no-show can be undone only on the day it was marked, and that day is over.");

        var refused = await PostAsync(client, UndoPath(visit), await GetAsync(client, "/admin/settings/cancellation-policy"));

        refused.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await GetAsync(client, DayPath(visit))).ShouldContain("A no-show can be undone only on the day it was marked, and that day is over.");
        (await StatusAsync(visit.Id)).ShouldBe(AppointmentStatus.NoShow);
        (await HistoryAsync(visit.Id)).Count.ShouldBe(2);
    }

    [Fact]
    public async Task A_visit_that_is_not_a_no_show_and_one_of_an_erased_client_are_refused()
    {
        var cancelled = await VisitAsync(Now - Duration.FromHours(1), AppointmentStatus.CancelledBySalon);
        var visit = await VisitAsync(Now - Duration.FromHours(3), AppointmentStatus.Booked);
        using var client = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        await MarkAsync(client, visit);
        var page = await GetAsync(client, CardPath(visit));

        await PostAsync(client, UndoPath(cancelled), page);
        (await GetAsync(client, DayPath(cancelled))).ShouldContain("This visit is not marked as a no-show. Nothing was changed.");
        (await StatusAsync(cancelled.Id)).ShouldBe(AppointmentStatus.CancelledBySalon);

        await using (var scope = factory.CreateTenantScope(_studio.Id))
        {
            await scope.ServiceProvider.GetRequiredService<SalonDbContext>().Clients.Where(c => c.Id == _clientId).ExecuteUpdateAsync(c => c.SetProperty(x => x.ErasedAt, Now));
        }

        await PostAsync(client, UndoPath(visit), page);
        (await GetAsync(client, DayPath(visit))).ShouldContain("The client's details were erased, so this no-show cannot be undone.");
        (await StatusAsync(visit.Id)).ShouldBe(AppointmentStatus.NoShow);
    }

    [Fact]
    public async Task Another_salon_a_login_without_the_permission_and_a_post_without_a_token_get_nowhere()
    {
        var visit = await VisitAsync(Now - Duration.FromHours(1), AppointmentStatus.Booked);
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        await MarkAsync(owner, visit);
        var page = await GetAsync(owner, CardPath(visit));

        using var other = await factory.SignedInClientAsync(HostB, _polish.Id, Role.Owner);
        (await PostAsync(other, UndoPath(visit), await GetAsync(other, "/admin/settings/cancellation-policy"))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await GetAsync(other, DayPath(visit))).ShouldNotContain("Olivia Brown");

        using var staff = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Staff);
        (await PostAsync(staff, UndoPath(visit), page)).Headers.Location.ShouldNotBeNull().AbsolutePath.ShouldBe("/account/denied");

        (await owner.PostAsync(new Uri(UndoPath(visit), UriKind.Relative), new FormUrlEncodedContent([]))).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await StatusAsync(visit.Id)).ShouldBe(AppointmentStatus.NoShow);
        (await HistoryAsync(visit.Id)).Count.ShouldBe(2);
    }

    [Fact]
    public async Task A_polish_salon_reads_the_question_and_the_undo_in_polish()
    {
        var (staff, service) = await VisitSeed.SalonAsync(factory, _polish.Id);
        var person = await VisitSeed.ClientAsync(factory, _polish.Id, "Zofia", "Nowak");
        var id = await VisitSeed.AppointmentAsync(factory, _polish.Id, person, staff, service, Now - Duration.FromHours(1), AppointmentStatus.Booked);
        var visit = new Visit(id, Now - Duration.FromHours(1));
        using var client = await factory.SignedInClientAsync(HostB, _polish.Id, Role.Owner);

        var card = await GetAsync(client, CardPath(visit));
        card.ShouldContain("Oznaczyć tę wizytę jako nieobecność?");
        await PostAsync(client, $"/admin/appointments/{id}/no-show", card);

        (await GetAsync(client, CardPath(visit))).ShouldContain("Cofnij nieobecność");
    }

    private sealed record Visit(Guid Id, Instant Start);

    private static string CardPath(Visit visit) => $"/admin/appointments/calendar/{visit.Id}";

    private static string FeePath(Visit visit) => $"/admin/payments/fees/{visit.Id}";

    private static string UndoPath(Visit visit) => $"/admin/appointments/{visit.Id}/undo-no-show";

    /// <summary>The day list of the visit's own day, whatever hour the test runs at.</summary>
    private static string DayPath(Visit visit) => $"/admin/appointments?date={LocalDatePattern.Iso.Format(visit.Start.InZone(London).Date)}";

    private static int Count(string html, string needle) => html.Split(needle).Length - 1;

    private async Task<Visit> VisitAsync(Instant start, AppointmentStatus status)
        => new(await VisitSeed.AppointmentAsync(factory, _studio.Id, _clientId, _staffId, _serviceId, start, status), start);

    /// <summary>Marks the visit as the desk does, so the history row carries the moment and the person.</summary>
    private async Task MarkAsync(HttpClient client, Visit visit)
    {
        (await PostAsync(client, $"/admin/appointments/{visit.Id}/no-show", await GetAsync(client, CardPath(visit)))).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await StatusAsync(visit.Id)).ShouldBe(AppointmentStatus.NoShow);
    }

    private static async Task<HttpResponseMessage> UndoAsync(HttpClient client, Visit visit)
        => await PostAsync(client, UndoPath(visit), await GetAsync(client, CardPath(visit)));

    private async Task SavePolicyAsync(int noShowPercent)
    {
        await using var scope = factory.CreateTenantScope(_studio.Id);
        await scope.ServiceProvider.GetRequiredService<ISettingService>().SaveAsync(new CancellationPolicySettings { NoShowFeePercent = noShowPercent });
    }

    private async Task<Guid> AddLineAsync(Guid appointmentId, ClientAccountEntryKind kind, decimal amount, Guid? relatedTo = null)
    {
        await using var scope = factory.CreateTenantScope(_studio.Id);
        var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
        var line = new ClientAccountEntry
        {
            TenantId = _studio.Id,
            ClientId = _clientId,
            AppointmentId = appointmentId,
            Kind = kind,
            Amount = amount,
            Currency = "GBP",
            Method = PaymentMethod.Cash,
            RelatedEntryId = relatedTo,
            At = Now - Duration.FromDays(1),
        };
        db.ClientAccountEntries.Add(line);
        await db.SaveChangesAsync();
        return line.Id;
    }

    /// <summary>The visit's time, freed by a later visit and kept for a client on the waiting list (ADR 0065).</summary>
    private async Task<Guid> KeepAsync(Visit visit)
    {
        await using var scope = factory.CreateTenantScope(_studio.Id);
        var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
        var entry = new WaitlistEntry
        {
            TenantId = _studio.Id,
            ClientId = _clientId,
            ServiceId = _serviceId,
            CreatedAt = Now,
        };
        var offer = new WaitlistOffer
        {
            TenantId = _studio.Id,
            WaitlistEntryId = entry.Id,
            ServiceId = _serviceId,
            StaffMemberId = _staffId,
            Start = visit.Start,
            End = visit.Start + Duration.FromMinutes(30),
            Token = Core.Booking.PublicBookingToken.Generate(),
            OfferedAt = Now,
            HeldUntil = Now + Duration.FromHours(2),
        };
        db.WaitlistEntries.Add(entry);
        db.WaitlistOffers.Add(offer);
        await db.SaveChangesAsync();
        return offer.Id;
    }

    private async Task<AppointmentStatus> StatusAsync(Guid appointmentId)
    {
        await using var scope = factory.CreateTenantScope(_studio.Id);
        return await scope.ServiceProvider.GetRequiredService<SalonDbContext>().Appointments.AsNoTracking().Where(a => a.Id == appointmentId).Select(a => a.Status).SingleAsync();
    }

    private async Task<List<AppointmentStatusChange>> HistoryAsync(Guid appointmentId)
    {
        await using var scope = factory.CreateTenantScope(_studio.Id);
        return await scope.ServiceProvider.GetRequiredService<SalonDbContext>().AppointmentStatusChanges.AsNoTracking()
            .Where(c => c.AppointmentId == appointmentId).OrderBy(c => c.At).ThenBy(c => c.Id).ToListAsync();
    }

    private async Task<List<ClientAccountEntry>> EntriesAsync()
    {
        await using var scope = factory.CreateTenantScope(_studio.Id);
        return await scope.ServiceProvider.GetRequiredService<SalonDbContext>().ClientAccountEntries.AsNoTracking().OrderBy(e => e.At).ThenBy(e => e.Id).ToListAsync();
    }

    private static async Task<string> GetAsync(HttpClient client, string path)
    {
        var response = await client.GetAsync(new Uri(path, UriKind.Relative));
        response.StatusCode.ShouldBe(HttpStatusCode.OK, path);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string path, string pageWithToken, Dictionary<string, string>? fields = null)
    {
        var form = fields ?? [];
        form["__RequestVerificationToken"] = IdentityTestClient.AntiForgeryToken(pageWithToken);
        return await client.PostAsync(new Uri(path, UriKind.Relative), new FormUrlEncodedContent(form));
    }
}