using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Salon.Core.Cqrs;
using Salon.Core.Identity;
using Salon.Core.Paging;
using Salon.Services.Clients;
using Salon.Services.Localization;
using Salon.Web.Framework.Controllers;
using Salon.Web.Framework.Lists;
using Salon.Web.Framework.Mvc;

namespace Salon.Web.Features.Clients.SearchClients;

/// <summary>
/// The client list at <c>/admin/clients?sort=&amp;q=&amp;page=</c>: the front desk types a name or a few digits of a
/// phone and taps the card, or pages through every client with their last visit, A–Z or the latest visit first (ADR
/// 0124), through the shared filter tiles and pager (ADR 0032). Tenant only, for signed-in users with
/// <see cref="Permissions.ClientsView"/> (ADR 0009, ADR 0011).
/// </summary>
[RequireTenant]
[RequirePermission(Permissions.ClientsView)]
[Route("admin/clients")]
public sealed class SearchClientsController(IDispatcher dispatcher, ILocalizationService localizer) : SalonControllerBase
{
    public const int MaxQueryLength = 100;
    public const string Path = "/admin/clients";
    public const string SortParameter = "sort";

    /// <summary>The address value of <see cref="ClientListOrder.RecentVisit"/>; A–Z is the address without one.</summary>
    public const string RecentSort = "recent";

    [HttpGet("")]
    public async Task<IActionResult> Index(string? q, string? sort, int? page, CancellationToken cancellationToken)
    {
        var query = q?.Trim() is { Length: > 0 } text ? text[..Math.Min(text.Length, MaxQueryLength)] : null;
        var order = sort == RecentSort ? ClientListOrder.RecentVisit : ClientListOrder.Name;
        var clients = await dispatcher.SendAsync(new SearchClientsQuery(query, order, page), cancellationToken);

        var tiles = new FilterTilesModel(
            localizer["Clients.Search.OrderLabel"],
            [
                new("name", localizer["Clients.Search.OrderByName"], ListAddress(ClientListOrder.Name, query), order == ClientListOrder.Name),
                new(RecentSort, localizer["Clients.Search.OrderByRecent"], ListAddress(ClientListOrder.RecentVisit, query), order == ClientListOrder.RecentVisit),
            ]);

        return View(new SearchClientsViewModel(
            query,
            clients,
            tiles,
            PagerModel.For(clients, number => ListAddress(order, query, number)),
            SortValue(order),
            TakeFlash()));
    }

    private static string? SortValue(ClientListOrder order) => order == ClientListOrder.RecentVisit ? RecentSort : null;

    private static string ListAddress(ClientListOrder order, string? query, int page = 1)
        => ListUrl.Build(
            Path,
            (SortParameter, SortValue(order)),
            (ListUrl.SearchParameter, query),
            (ListUrl.PageParameter, page.ToString(CultureInfo.InvariantCulture)));
}

/// <param name="Query">What was searched for, echoed in the box and the empty state; null for the unfiltered list.</param>
/// <param name="Clients">The page of matches in the chosen order; an empty list shows the empty state.</param>
/// <param name="Order">The two orders as filter tiles, the chosen one marked.</param>
/// <param name="Pager">Where the page sits; the shared pager shows nothing when one page holds them all.</param>
/// <param name="Sort">The order's address value, carried by the search form so a search keeps it; null for A–Z.</param>
/// <param name="Flash">Confirmation left by the previous request (post-redirect-get), if any.</param>
public sealed record SearchClientsViewModel(
    string? Query,
    Paged<ClientListRow> Clients,
    FilterTilesModel Order,
    PagerModel Pager,
    string? Sort,
    string? Flash)
{
    /// <summary>A salon without a single client has nothing to order: the empty state is enough.</summary>
    public bool ShowsOrder => Clients.Total > 0 || Query is not null;
}