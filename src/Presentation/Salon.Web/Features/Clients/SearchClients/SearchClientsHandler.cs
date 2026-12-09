using Salon.Core.Cqrs;
using Salon.Core.Paging;
using Salon.Services.Clients;

namespace Salon.Web.Features.Clients.SearchClients;

/// <summary>
/// Reads through the client service only, which never projects the health notes column (ADR 0011) and counts and cuts
/// the page in the database (ADR 0124).
/// </summary>
public sealed class SearchClientsHandler(IClientService clients) : IRequestHandler<SearchClientsQuery, Paged<ClientListRow>>
{
    public Task<Paged<ClientListRow>> HandleAsync(SearchClientsQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return clients.ListAsync(request.Query, request.Order, request.Page, SearchClientsQuery.PageSize, cancellationToken);
    }
}