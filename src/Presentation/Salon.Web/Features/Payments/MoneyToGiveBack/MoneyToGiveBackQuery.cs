using System.Globalization;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using Salon.Core.Cqrs;
using Salon.Core.Domain;
using Salon.Core.Paging;
using Salon.Core.Payments;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Services.Payments;
using Salon.Services.Tenancy;
using Salon.Web.Framework.Lists;

namespace Salon.Web.Features.Payments.MoneyToGiveBack;

/// <summary>
/// The cancelled visits whose money the salon has to act on (ADR 0173), the longest waiting first, one page of them. A
/// query: no transaction, tenant required. A page number that does not exist is moved to the nearest that does.
/// </summary>
public sealed record MoneyToGiveBackQuery(int? Page) : IQuery<Paged<MoneyToGiveBackRow>>;

/// <summary>One visit of the list; the times are local to the salon.</summary>
/// <param name="WhyKey">The resource key of why it is here: cancelled in time, by the salon, or late and asked for.</param>
/// <param name="CanKeep">Only a late one the client asked about can be answered with "keep".</param>
public sealed record MoneyToGiveBackRow(Guid AppointmentId, Guid ClientId, string ClientName, string ServiceName, LocalDateTime Start, Money Held, string WhyKey, LocalDate Since, bool CanKeep, bool OnlyDeposit)
{
    public string? Reason { get; init; }

    /// <summary>The page the money goes back on: the deposit's own (ADR 0156), or the visit's bill (ADR 0168).</summary>
    public required string GiveBackPath { get; init; }

    /// <summary>Keeps the client's name and words out of any log line that prints the record.</summary>
    public override string ToString() => $"{nameof(MoneyToGiveBackRow)} {{ AppointmentId = {AppointmentId} }}";
}

/// <param name="Error">Why the last answer changed nothing, already localized.</param>
public sealed record MoneyToGiveBackViewModel(Paged<MoneyToGiveBackRow> Visits, PagerModel Pager, string? Flash, string? Error, CultureInfo Culture);

/// <summary>The service says which visits and how much; this only adds the clients' names to the page that is shown.</summary>
public sealed class MoneyToGiveBackHandler(SalonDbContext db, IMoneyBackService moneyBack, ITenantContext tenantContext, ITenantLookup tenantLookup)
    : IRequestHandler<MoneyToGiveBackQuery, Paged<MoneyToGiveBackRow>>
{
    public async Task<Paged<MoneyToGiveBackRow>> HandleAsync(MoneyToGiveBackQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        // The tenant guard has already refused tenant-less requests; this only narrows the type.
        var tenantId = tenantContext.TenantId ?? throw new TenantViolationException($"{nameof(MoneyToGiveBackQuery)} requires a tenant in scope.");
        var tenant = await tenantLookup.FindByIdAsync(tenantId, cancellationToken)
            ?? throw new InvalidOperationException($"Tenant {tenantId} is in scope but has no row.");
        var zone = DateTimeZoneProviders.Tzdb[tenant.TimeZoneId];

        var page = Pages.Cut(await moneyBack.ListToDoAsync(cancellationToken), request.Page);
        var clientIds = page.Items.Select(v => v.ClientId).Distinct().ToArray();
        var clients = await db.Clients.AsNoTracking()
            .Where(c => clientIds.Contains(c.Id))
            .Select(c => new { c.Id, c.FirstName, c.LastName })
            .ToDictionaryAsync(c => c.Id, c => $"{c.FirstName} {c.LastName}".Trim(), cancellationToken);

        var rows = page.Items.Select(v => new MoneyToGiveBackRow(
            v.AppointmentId,
            v.ClientId,
            clients.GetValueOrDefault(v.ClientId, string.Empty),
            v.ServiceName,
            v.Start.InZone(zone).LocalDateTime,
            v.Held,
            "Payments.MoneyBack.Why." + (v.State == MoneyBackState.Asked ? "Asked" : v.Status == Core.Appointments.AppointmentStatus.CancelledBySalon ? "Salon" : "InTime"),
            v.WaitingSince.InZone(zone).Date,
            v.State == MoneyBackState.Asked,
            v.OnlyDeposit)
        {
            Reason = v.Reason,
            GiveBackPath = MoneyToGiveBackController.GiveBackPath(v.AppointmentId, v.HoldsDeposit),
        }).ToArray();
        return new Paged<MoneyToGiveBackRow>(rows, page.Page, page.PageSize, page.Total);
    }
}