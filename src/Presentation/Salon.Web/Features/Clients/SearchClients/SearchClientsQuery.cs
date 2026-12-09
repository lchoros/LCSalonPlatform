using Salon.Core.Cqrs;
using Salon.Core.Paging;
using Salon.Services.Clients;

namespace Salon.Web.Features.Clients.SearchClients;

/// <summary>
/// One page of the current salon's clients matching a name prefix or phone digits, each with their last visit (ADR
/// 0124); a blank query lists them all. A query: no transaction, tenant required.
/// </summary>
/// <param name="Query">What was searched for; null for the whole list.</param>
/// <param name="Order">A–Z or the latest visit first.</param>
/// <param name="Page">1-based; out of range moves to the nearest page.</param>
public sealed record SearchClientsQuery(string? Query, ClientListOrder Order = ClientListOrder.Name, int? Page = null) : IQuery<Paged<ClientListRow>>
{
    /// <summary>Rows a page, as on the other admin lists of rows (vouchers, waiting list, visits without an outcome).</summary>
    public const int PageSize = Pages.DefaultPageSize;
}