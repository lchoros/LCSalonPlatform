using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Salon.Core.Appointments;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Services.Appointments;
using Salon.Services.Clients;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Clients;

/// <summary>
/// What belongs to a card that was merged away (ADR 0017, ADR 0158). Cards merged one into the next are one person:
/// erasing the last card and copying its data reach every one of them, within the salon. What the merged card was
/// waiting for follows to the kept card, with one open wish per service at the earlier place in the queue.
/// </summary>
[Collection(SharedDatabase.Name)]
public class MergedCardsTests(SalonWebApplicationFactory factory) : IAsyncLifetime
{
    private static readonly Instant Now = Instant.FromUnixTimeSeconds(SystemClock.Instance.GetCurrentInstant().ToUnixTimeSeconds());
    private static readonly LocalDate Today = Now.InZone(DateTimeZoneProviders.Tzdb["Europe/London"]).Date;

    private Tenant _studio = null!;
    private Tenant _other = null!;
    private Guid _anna;
    private Guid _cut;

    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        _studio = await factory.CreateTenantAsync("studio-20", name: "Studio 20");
        _other = await factory.CreateTenantAsync("salon-two", name: "Salon Two");
        (_anna, _cut) = await VisitSeed.SalonAsync(factory, _studio.Id);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Erasing_reaches_every_card_merged_in_a_chain_and_no_other_card()
    {
        var first = await ClientAsync("Zenobia", "Quilfeather");
        var second = await ClientAsync("Zen", "Quillfeather");
        var third = await ClientAsync("Zenobia", "Quill");
        var kept = await ClientAsync("Zenobia", "Quillfeather");
        var stranger = await ClientAsync("Mia", "Green");
        var strangersDuplicate = await ClientAsync("Mia", "Greene");
        await MergeAsync(second, first);
        await MergeAsync(third, second);
        await MergeAsync(kept, third);
        await MergeAsync(stranger, strangersDuplicate);

        (await DataAsync(s => s.EraseAsync(kept, null))).Outcome.ShouldBe(ErasureOutcome.Erased);

        var rows = await DbAsync(db => db.Clients.AsNoTracking().ToDictionaryAsync(c => c.Id));
        foreach (var id in new[] { first, second, third, kept })
        {
            (rows[id].FullName, rows[id].ErasedAt.HasValue).ShouldBe(("Erased client", true));
        }

        (rows[stranger].FullName, rows[stranger].ErasedAt).ShouldBe(("Mia Green", null));
        (rows[strangersDuplicate].FullName, rows[strangersDuplicate].ErasedAt).ShouldBe(("Mia Greene", null));
    }

    [Fact]
    public async Task Another_salons_card_is_never_erased_or_counted_whatever_it_points_at()
    {
        var kept = await ClientAsync("Zenobia", "Quillfeather");
        var foreign = await VisitSeed.ClientAsync(factory, _other.Id, "Noah", "Adams");

        // Cannot happen through the service; written by hand to prove that the walk stays behind the tenant filter.
        await PointAsync(foreign, kept, _other.Id);

        (await DataAsync(s => s.GetCopyAsync(kept, null))).ShouldNotBeNull().MergedCards.ShouldBe(0);
        (await DataAsync(s => s.EraseAsync(kept, null))).Outcome.ShouldBe(ErasureOutcome.Erased);

        var row = await DbAsync(db => db.Clients.AsNoTracking().SingleAsync(c => c.Id == foreign), _other.Id);
        (row.FullName, row.ErasedAt).ShouldBe(("Noah Adams", null));
    }

    [Fact]
    public async Task A_copy_counts_the_whole_chain_and_cards_that_point_at_each_other_do_not_hang_it()
    {
        var first = await ClientAsync("Olivia", "Browne");
        var second = await ClientAsync("Olivia", "Brow");
        var kept = await ClientAsync("Olivia", "Brown");
        await MergeAsync(second, first);
        await MergeAsync(kept, second);

        (await DataAsync(s => s.GetCopyAsync(kept, null))).ShouldNotBeNull().MergedCards.ShouldBe(2);

        // A merge refuses this; a hand-made repair of the data might not.
        await PointAsync(kept, first);
        (await DataAsync(s => s.GetCopyAsync(kept, null)).WaitAsync(TimeSpan.FromSeconds(30))).ShouldNotBeNull().MergedCards.ShouldBe(2);
    }

    [Fact]
    public async Task A_request_left_on_a_card_merged_before_requests_followed_is_copied_counted_and_erased()
    {
        var first = await ClientAsync("Olivia", "Browne");
        var second = await ClientAsync("Olivia", "Brow");
        var kept = await ClientAsync("Olivia", "Brown");
        await MergeAsync(second, first);
        await MergeAsync(kept, second);
        await WishAsync(first, Now - Duration.FromDays(9), note: "before her holiday");

        (await DataAsync(s => s.GetCopyAsync(kept, null))).ShouldNotBeNull().Waitlist.ShouldHaveSingleItem().Note.ShouldBe("before her holiday");
        (await DataAsync(s => s.PreviewErasureAsync(kept))).ShouldNotBeNull().WaitlistEntriesRemoved.ShouldBe(1);
        (await DataAsync(s => s.EraseAsync(kept, null))).Outcome.ShouldBe(ErasureOutcome.Erased);
        (await EntriesAsync()).ShouldBeEmpty();
    }

    [Fact]
    public async Task What_the_merged_card_waited_for_follows_to_the_kept_card_open_and_closed()
    {
        var kept = await VisitSeed.ClientAsync(factory, _studio.Id, "Olivia", "Brown", "+447700900123");
        var source = await ClientAsync("Olivia", "Browne");
        var open = await WishAsync(source, Now - Duration.FromDays(4), _anna, Today.PlusDays(1), Today.PlusDays(9), "mornings only");
        var ended = await WishAsync(source, Now - Duration.FromDays(40), closedAt: Now - Duration.FromDays(30));

        await MergeAsync(kept, source);

        var entries = await EntriesAsync();
        entries.Select(e => e.Id).ShouldBe([ended, open]);
        entries.ShouldAllBe(e => e.ClientId == kept);
        entries[0].Outcome.ShouldBe(WaitlistOutcome.Removed);
        var wish = entries[1];
        (wish.CreatedAt, wish.StaffMemberId, wish.NotBefore, wish.NotAfter, wish.Note, wish.ClosedAt)
            .ShouldBe((Now - Duration.FromDays(4), _anna, Today.PlusDays(1), Today.PlusDays(9), "mornings only", null));

        // The desk sees somebody it can call.
        var item = (await WaitlistAsync(s => s.ListWaitingAsync())).ShouldHaveSingleItem();
        (item.ClientId, item.ClientPhone).ShouldBe((kept, "+447700900123"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Two_cards_waiting_for_the_same_service_are_one_wish_at_the_earlier_place(bool sourceAskedFirst)
    {
        var kept = await ClientAsync("Olivia", "Brown");
        var source = await ClientAsync("Olivia", "Browne");
        var (firstCard, secondCard) = sourceAskedFirst ? (source, kept) : (kept, source);
        var earlier = await WishAsync(firstCard, Now - Duration.FromDays(5), _anna, Today.PlusDays(2), Today.PlusDays(6), "mornings only");
        var later = await WishAsync(secondCard, Now - Duration.FromDays(1), null, Today.PlusDays(4), Today.PlusDays(12), "call after work", lastToldAt: Now - Duration.FromHours(2));

        await MergeAsync(kept, source);

        var entries = await EntriesAsync();
        entries.Count.ShouldBe(2, "a wish is closed, never deleted (ADR 0041)");
        entries.ShouldAllBe(e => e.ClientId == kept);
        var open = entries.Single(e => e.ClosedAt == null);
        (open.Id, open.CreatedAt).ShouldBe((earlier, Now - Duration.FromDays(5)), "the earlier place in the queue");
        (open.StaffMemberId, open.NotBefore, open.NotAfter).ShouldBe((null, Today.PlusDays(2), Today.PlusDays(12)), "every day and person either card asked for");
        open.Note.ShouldNotBeNull().ShouldContain("mornings only");
        open.Note.ShouldContain("call after work");
        open.LastToldAt.ShouldBe(Now - Duration.FromHours(2), "told on either card is told: not texted twice in a day");
        var closed = entries.Single(e => e.Id == later);
        closed.Outcome.ShouldBe(WaitlistOutcome.Merged);
        closed.Note.ShouldBe("call after work", "as it was asked");
        (await WaitlistAsync(s => s.CountWaitingAsync())).ShouldBe(1);
    }

    [Fact]
    public async Task A_wish_whose_days_have_passed_gives_its_place_but_not_its_days()
    {
        var kept = await ClientAsync("Olivia", "Brown");
        var source = await ClientAsync("Olivia", "Browne");
        var past = await WishAsync(kept, Now - Duration.FromDays(30), null, null, Today.PlusDays(-3), "before her holiday");
        await WishAsync(source, Now - Duration.FromDays(1), _anna, Today.PlusDays(4), Today.PlusDays(8), "mornings only");

        await MergeAsync(kept, source);

        // As when the client asks again on one card (ADR 0041): the place is kept, the new wish counts.
        var open = (await EntriesAsync()).Single(e => e.ClosedAt == null);
        (open.Id, open.StaffMemberId, open.NotBefore, open.NotAfter, open.Note).ShouldBe((past, _anna, Today.PlusDays(4), Today.PlusDays(8), "mornings only"));
    }

    [Fact]
    public async Task A_time_kept_for_the_merged_card_is_still_kept_for_the_one_open_wish()
    {
        var kept = await ClientAsync("Olivia", "Brown");
        var source = await ClientAsync("Olivia", "Browne");
        var earlier = await WishAsync(kept, Now - Duration.FromDays(5));
        var later = await WishAsync(source, Now - Duration.FromDays(1));
        var offer = await OfferAsync(later, Now + Duration.FromDays(2));

        await MergeAsync(kept, source);

        var row = await DbAsync(db => db.WaitlistOffers.AsNoTracking().SingleAsync(o => o.Id == offer));
        (row.WaitlistEntryId, row.EndedAt).ShouldBe((earlier, null), "the link in their text still books it");
    }

    [Fact]
    public async Task Each_wish_with_a_time_kept_leaves_one_kept_time_to_the_open_wish()
    {
        var kept = await ClientAsync("Olivia", "Brown");
        var source = await ClientAsync("Olivia", "Browne");
        var earlier = await WishAsync(kept, Now - Duration.FromDays(5));
        var later = await WishAsync(source, Now - Duration.FromDays(1));
        var stays = await OfferAsync(earlier, Now + Duration.FromDays(2));
        var passedOn = await OfferAsync(later, Now + Duration.FromDays(3));

        await MergeAsync(kept, source);

        var offers = await DbAsync(db => db.WaitlistOffers.AsNoTracking().ToDictionaryAsync(o => o.Id, o => o.WaitlistEntryId));
        offers[stays].ShouldBe(earlier);
        offers[passedOn].ShouldBe(later, "one client holds one time (ADR 0065); the clock passes the other on, its wish being closed");
    }

    [Fact]
    public async Task A_booking_made_just_before_the_merge_still_ends_the_wait_after_it()
    {
        var kept = await ClientAsync("Olivia", "Brown");
        var source = await ClientAsync("Olivia", "Browne");
        await WishAsync(source, Now - Duration.FromDays(1));
        var visit = await VisitSeed.AppointmentAsync(factory, _studio.Id, source, _anna, _cut, Now + Duration.FromDays(2), AppointmentStatus.Booked);

        await MergeAsync(kept, source);

        // The outbox brings the booking up to a minute later, with the client id the visit had then.
        (await WaitlistAsync(s => s.CloseForBookingAsync(source, _cut, visit))).ShouldBe(1);
        (await EntriesAsync()).ShouldHaveSingleItem().Outcome.ShouldBe(WaitlistOutcome.Booked);
    }

    private Task<Guid> ClientAsync(string firstName, string lastName) => VisitSeed.ClientAsync(factory, _studio.Id, firstName, lastName);

    private async Task MergeAsync(Guid targetId, Guid sourceId)
    {
        await using var scope = factory.CreateTenantScope(_studio.Id);
        await scope.ServiceProvider.GetRequiredService<IClientService>().MergeAsync(targetId, sourceId, null);
    }

    private Task<int> PointAsync(Guid clientId, Guid mergedInto, Guid? tenantId = null)
        => DbAsync(db => db.Clients.Where(c => c.Id == clientId).ExecuteUpdateAsync(s => s.SetProperty(c => c.MergedIntoClientId, mergedInto)), tenantId);

    private async Task<Guid> WishAsync(
        Guid clientId,
        Instant createdAt,
        Guid? staffId = null,
        LocalDate? notBefore = null,
        LocalDate? notAfter = null,
        string? note = null,
        Instant? lastToldAt = null,
        Instant? closedAt = null)
    {
        var entry = new WaitlistEntry
        {
            ClientId = clientId,
            ServiceId = _cut,
            StaffMemberId = staffId,
            NotBefore = notBefore,
            NotAfter = notAfter,
            Note = note,
            CreatedAt = createdAt,
            LastToldAt = lastToldAt,
            ClosedAt = closedAt,
            Outcome = closedAt is null ? null : WaitlistOutcome.Removed,
        };
        await DbAsync(db =>
        {
            db.WaitlistEntries.Add(entry);
            return db.SaveChangesAsync();
        });
        return entry.Id;
    }

    private async Task<Guid> OfferAsync(Guid entryId, Instant start)
    {
        var offer = new WaitlistOffer
        {
            WaitlistEntryId = entryId,
            ServiceId = _cut,
            StaffMemberId = _anna,
            Start = start,
            End = start + Duration.FromMinutes(30),
            Token = Salon.Core.Booking.PublicBookingToken.Generate(),
            OfferedAt = Now,
            HeldUntil = Now + Duration.FromHours(1),
        };
        await DbAsync(db =>
        {
            db.WaitlistOffers.Add(offer);
            return db.SaveChangesAsync();
        });
        return offer.Id;
    }

    private Task<List<WaitlistEntry>> EntriesAsync() => DbAsync(db => db.WaitlistEntries.AsNoTracking().OrderBy(e => e.CreatedAt).ToListAsync());

    private Task<T> DbAsync<T>(Func<SalonDbContext, Task<T>> act, Guid? tenantId = null) => ScopedAsync(act, tenantId);

    private Task<T> DataAsync<T>(Func<IClientDataService, Task<T>> act) => ScopedAsync(act);

    private Task<T> WaitlistAsync<T>(Func<IWaitlistService, Task<T>> act) => ScopedAsync(act);

    private async Task<T> ScopedAsync<TService, T>(Func<TService, Task<T>> act, Guid? tenantId = null)
        where TService : notnull
    {
        await using var scope = factory.CreateTenantScope(tenantId ?? _studio.Id);
        return await act(scope.ServiceProvider.GetRequiredService<TService>());
    }
}