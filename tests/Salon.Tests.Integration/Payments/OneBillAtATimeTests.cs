using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Salon.Core.Appointments;
using Salon.Core.Payments;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Services.Payments;
using Salon.Tests.Integration.Clients;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Payments;

/// <summary>
/// Two desks touching the bill of one visit at the same moment (ADR 0156): the second waits for the first and sees what
/// it wrote, whether that is money, a gift voucher or a deposit going back. Each test runs two real transactions on two
/// connections. The first is held open after it has written; it commits only once the database itself says the second is
/// waiting for a lock, or the second has gone through without waiting. No outcome depends on timing. A cut is £20.
/// </summary>
[Collection(SharedDatabase.Name)]
public class OneBillAtATimeTests(SalonWebApplicationFactory factory) : IAsyncLifetime
{
    private static readonly Instant Now = SystemClock.Instance.GetCurrentInstant();

    private Tenant _studio = null!;
    private Guid _staffId;
    private Guid _serviceId;
    private Guid _clientId;

    /// <summary>One way of taking money, or a voucher, toward a visit.</summary>
    public enum Way
    {
        /// <summary>All that is left, by card.</summary>
        RestByCard,

        /// <summary>All that is left, in cash.</summary>
        RestInCash,

        /// <summary>£15 in cash, the rest later.</summary>
        PartInCash,

        /// <summary>A voucher with £15 on it.</summary>
        Voucher,

        /// <summary>Another voucher with £15 on it.</summary>
        OtherVoucher,
    }

    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        _studio = await factory.CreateTenantAsync("studio-20", name: "Studio 20");
        (_staffId, _serviceId) = await VisitSeed.SalonAsync(factory, _studio.Id);
        _clientId = await VisitSeed.ClientAsync(factory, _studio.Id, "Olivia", "Brown", "+447700900123");
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Theory]
    [InlineData(Way.RestByCard, Way.Voucher, 20, 0)]
    [InlineData(Way.Voucher, Way.RestByCard, 15, 5)]
    [InlineData(Way.RestInCash, Way.Voucher, 20, 0)]
    [InlineData(Way.Voucher, Way.RestInCash, 15, 5)]
    [InlineData(Way.PartInCash, Way.Voucher, 15, 5)]
    [InlineData(Way.Voucher, Way.PartInCash, 15, 0)]
    [InlineData(Way.Voucher, Way.OtherVoucher, 15, 5)]
    public async Task A_voucher_and_anything_else_at_the_same_moment_never_add_up_to_more_than_the_visit_costs(Way first, Way second, int firstTakes, int secondTakes)
    {
        var visit = await VisitAsync(AppointmentStatus.Arrived);
        var codes = new Dictionary<Way, string> { [Way.Voucher] = await SellAsync(15m), [Way.OtherVoucher] = await SellAsync(15m) };

        var (waited, refused) = await AtOnceAsync(s => TakeAsync(s, first, visit, codes), s => TakeAsync(s, second, visit, codes));

        var lines = await LinesAsync(visit);
        lines.Select(l => l.Amount).ShouldBe(secondTakes > 0 ? [firstTakes, secondTakes] : [firstTakes], string.Join(", ", lines.Select(l => $"{l.Kind} {l.Amount}")));
        waited.ShouldBeTrue("the second goes after the first, not beside it");
        if (secondTakes > 0)
        {
            refused.ShouldBeNull();
        }
        else if (second == Way.Voucher)
        {
            refused.ShouldBeOfType<GiftVoucherException>().Refusal.ShouldBe(GiftVoucherRefusal.NothingToPay);
        }
        else
        {
            refused.ShouldBeOfType<ClientAccountException>().Refusal.ShouldBe(ClientAccountRefusal.PartNotLessThanDue);
        }

        // What did not go onto the bill is still on the vouchers.
        var used = lines.Where(l => l.Kind == ClientAccountEntryKind.VoucherRedeemed).Sum(l => l.Amount);
        await using var scope = factory.CreateTenantScope(_studio.Id);
        (await scope.ServiceProvider.GetRequiredService<SalonDbContext>().GiftVouchers.SumAsync(v => v.Balance)).ShouldBe(30m - used);
    }

    [Fact]
    public async Task A_deposit_cannot_go_back_while_the_bill_it_came_off_is_being_paid()
    {
        var visit = await VisitWithDepositAsync(5m);

        var (waited, refused) = await AtOnceAsync(
            s => Account(s).PayBillAsync(visit, PaymentMethod.CardAtSalonTerminal, [], null),
            s => Account(s).ReturnDepositAsync(visit, PaymentMethod.Cash, null));

        (await LinesAsync(visit)).Select(l => (l.Kind, l.Amount)).ShouldBe([(ClientAccountEntryKind.DepositPaid, 5m), (ClientAccountEntryKind.VisitPayment, 15m)]);
        waited.ShouldBeTrue();
        refused.ShouldBeOfType<ClientAccountException>().Refusal.ShouldBe(ClientAccountRefusal.DepositUsedOnPaidBill);
    }

    [Fact]
    public async Task A_bill_paid_while_the_deposit_goes_back_is_paid_in_full()
    {
        var visit = await VisitWithDepositAsync(5m);

        var (waited, refused) = await AtOnceAsync(
            s => Account(s).ReturnDepositAsync(visit, PaymentMethod.Cash, null),
            s => Account(s).PayBillAsync(visit, PaymentMethod.CardAtSalonTerminal, [], null));

        (await LinesAsync(visit)).Select(l => (l.Kind, l.Amount)).ShouldBe(
        [
            (ClientAccountEntryKind.DepositPaid, 5m),
            (ClientAccountEntryKind.DepositReturned, 5m),
            (ClientAccountEntryKind.VisitPayment, 20m),
        ]);
        waited.ShouldBeTrue();
        refused.ShouldBeNull();
    }

    private static Task TakeAsync(IServiceProvider services, Way way, Guid visit, Dictionary<Way, string> codes) => way switch
    {
        Way.RestByCard => Account(services).PayBillAsync(visit, PaymentMethod.CardAtSalonTerminal, [], null),
        Way.RestInCash => Account(services).PayBillAsync(visit, PaymentMethod.Cash, [], null),
        Way.PartInCash => Account(services).PayPartAsync(visit, 15m, PaymentMethod.Cash, null),
        _ => services.GetRequiredService<IGiftVoucherService>().ApplyAsync(visit, codes[way], null),
    };

    private static IClientAccountService Account(IServiceProvider services) => services.GetRequiredService<IClientAccountService>();

    /// <summary>
    /// Runs <paramref name="first"/> in a transaction and leaves it open, starts <paramref name="second"/> in another,
    /// and commits the first when the second waits for it or is done. Says whether it waited and how it was refused.
    /// </summary>
    private async Task<(bool Waited, Exception? Refused)> AtOnceAsync(Func<IServiceProvider, Task> first, Func<IServiceProvider, Task> second)
    {
        await using var one = factory.CreateTenantScope(_studio.Id);
        await using var held = await one.ServiceProvider.GetRequiredService<SalonDbContext>().Database.BeginTransactionAsync();
        await first(one.ServiceProvider);

        await using var two = factory.CreateTenantScope(_studio.Id);
        var other = two.ServiceProvider.GetRequiredService<SalonDbContext>().Database;
        await using var transaction = await other.BeginTransactionAsync();
        var backend = await other.SqlQuery<int>($"SELECT pg_backend_pid() AS \"Value\"").SingleAsync();
        var running = Task.Run(async () =>
        {
            await second(two.ServiceProvider);
            await transaction.CommitAsync();
        });

        var waited = await IsBlockedBeforeItEndsAsync(running, backend);
        await held.CommitAsync();
        try
        {
            await running;
            return (waited, null);
        }
        catch (Exception ex) when (ex is ClientAccountException or GiftVoucherException)
        {
            return (waited, ex);
        }
    }

    /// <summary>True once Postgres says the connection waits for another one's lock; false when the work ended without waiting.</summary>
    private async Task<bool> IsBlockedBeforeItEndsAsync(Task running, int backend)
    {
        await using var scope = factory.CreateTenantScope(_studio.Id);
        var watch = scope.ServiceProvider.GetRequiredService<SalonDbContext>().Database;
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        while (!running.IsCompleted)
        {
            if (await watch.SqlQuery<int>($"SELECT cardinality(pg_blocking_pids({backend})) AS \"Value\"").SingleAsync(limit.Token) > 0)
            {
                return true;
            }
        }

        return false;
    }

    private async Task<Guid> VisitWithDepositAsync(decimal deposit)
    {
        var visit = await VisitAsync(AppointmentStatus.Arrived);
        await using var scope = factory.CreateTenantScope(_studio.Id);
        await Account(scope.ServiceProvider).RecordDepositAsync(visit, deposit, PaymentMethod.Cash, null);
        return visit;
    }

    private Task<Guid> VisitAsync(AppointmentStatus status)
        => VisitSeed.AppointmentAsync(factory, _studio.Id, _clientId, _staffId, _serviceId, Now - Duration.FromMinutes(40), status);

    private async Task<string> SellAsync(decimal amount)
    {
        await using var scope = factory.CreateTenantScope(_studio.Id);
        return (await scope.ServiceProvider.GetRequiredService<IGiftVoucherService>().SellAsync(amount, PaymentMethod.CardAtSalonTerminal, null, null, null)).Code;
    }

    /// <summary>What is on the account for the visit, in the order it was written.</summary>
    private async Task<List<ClientAccountEntry>> LinesAsync(Guid visit)
    {
        await using var scope = factory.CreateTenantScope(_studio.Id);
        return await scope.ServiceProvider.GetRequiredService<SalonDbContext>().ClientAccountEntries.AsNoTracking()
            .Where(e => e.AppointmentId == visit)
            .OrderBy(e => e.At).ThenBy(e => e.Id)
            .ToListAsync();
    }
}
