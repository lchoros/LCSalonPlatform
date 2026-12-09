using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Salon.Core.Cqrs;
using Salon.Core.Domain;
using Salon.Core.Tenancy;
using Salon.Services.Localization;
using Salon.Services.Tenancy;
using Salon.Web.Framework.Booking;
using Salon.Web.Framework.Controllers;
using Salon.Web.Framework.Lists;
using Salon.Web.Framework.Mvc;

namespace Salon.Web.Features.Booking.ChooseService;

/// <summary>
/// Public, anonymous start of the booking flow at <c>/book</c> on the salon's host (ADR 0014): one tappable card per
/// active service or group of variants, under its category, each leading to the time picker. A salon with more than a
/// handful of services also gets category tiles, a search and pages (<c>?category=&amp;q=&amp;page=</c>, ADR 0032); an
/// address that cannot be read shows the whole first page. The platform domain has no booking page.
/// </summary>
[RequireTenant]
[Route("book")]
public sealed class ChooseServiceController(IDispatcher dispatcher, ITenantContext tenantContext, ITenantLookup tenantLookup, ILocalizationService localizer, IVisitBasket basket) : SalonControllerBase
{
    public const string CategoryParameter = "category";

    /// <summary>The value of <see cref="CategoryParameter"/> that asks for the services the salon ticked as popular (ADR 0094).</summary>
    public const string PopularCategory = "popular";

    [HttpGet("")]
    public async Task<IActionResult> Index(string? category, string? q, int? page, string? add, string? also, string? staff, string? with, string? date, string? from, string? start, CancellationToken cancellationToken)
    {
        // [RequireTenant] has already turned a tenant-less request into a 404.
        var tenant = await tenantLookup.FindByIdAsync(tenantContext.TenantId!.Value, cancellationToken);

        // "Add another service" (ADR 0095): the same list, but a tap adds to the booking that add, also and staff
        // describe. The day and the time already chosen ride along, so the client comes back to them.
        var adding = basket.IsOpen && Guid.TryParse(add, out var first)
            ? new AddingTo(first, basket.Read(also, first), Guid.TryParse(staff, out _) || staff == PublicBookingDefaults.AnyStaff ? staff : null)
            {
                // Who does each service so far, the day and the time: passed through as they came (ADR 0096). The service
                // added gets no answer of its own here: the staff step asks for it next (ADR 0104).
                Kept = [(VisitBasket.StaffParameter, Short(with, 160)), ("date", Short(date)), ("from", Short(from)), ("start", Short(start))],
            }
            : null;
        // A wide screen shows what the booking holds so far, and who does each service, beside the list (ADR 0094, "The
        // wide screen").
        var visit = adding is null
            ? null
            : adding.Extras.Zip(basket.ReadStaff(with, adding.Extras.Count), (service, who) => new VisitPick(service, who)).Prepend(new VisitPick(adding.First, adding.Staff)).ToList();
        // "Book with Anna" (ADR 0109): on the ordinary list, staff= narrows it to one person. Beside add= it belongs to the
        // booking being added to (ADR 0095), even where adding is switched off, and narrows nothing.
        var person = add is null && Guid.TryParse(staff, out var staffId) ? staffId : (Guid?)null;
        var choice = await dispatcher.SendAsync(
            new ChooseServiceQuery(Guid.TryParse(category, out var id) ? id : null, q, page, category == PopularCategory, visit, person),
            cancellationToken);
        var carried = adding?.Carried ?? choice.With?.Carried ?? [];
        var pager = Pager(choice, carried);
        return View(new ChooseServiceViewModel(tenant?.Name ?? string.Empty, choice, Filter(choice, carried), Search(choice, carried), pager)
        {
            Adding = adding,
            Subfilter = Subfilter(choice, carried),
            Miss = Miss(choice, carried),
            // Without a pager the list still says how much it holds, for the status line that announces a change (ADR 0114).
            ResultCount = choice.ShowFilters && choice.Entries.Total > 0 && !pager.IsNeeded ? localizer.Plural("Booking.Public.ResultCount", choice.Entries.Total) : null,
        });
    }

    /// <summary>A day or a time passed through to the time page, which reads it and drops what it cannot read.</summary>
    private static string? Short(string? value, int most = 40) => value is { Length: > 0 } && value.Length <= most ? value : null;

    /// <summary>The filter as the address says it: a category or a subcategory (ADR 0101), "popular", or nothing.</summary>
    private static string? Current(ServiceChoice choice) => choice.PopularOnly ? PopularCategory : choice.ChosenCategoryId?.ToString();

    private static string ListAddress(string? category, string? search, IReadOnlyList<(string Name, string? Value)> carried, int page = 1)
        => ListUrl.Build(
            PublicBookingDefaults.BookPath,
            [(CategoryParameter, category), (ListUrl.SearchParameter, search), (ListUrl.PageParameter, page.ToString(CultureInfo.InvariantCulture)), .. carried]);

    /// <summary>
    /// "All" and one tile per category in use; choosing a category keeps the search and starts at page one. Each tile
    /// says how many entries it holds under the search and the person (ADR 0114); one that holds none stays in its place.
    /// </summary>
    private FilterTilesModel Filter(ServiceChoice choice, IReadOnlyList<(string Name, string? Value)> carried)
    {
        var tiles = new List<FilterTile> { Counted(new("all", localizer["Booking.Public.AllCategories"], ListAddress(null, choice.Search, carried), choice.CategoryId is null && !choice.PopularOnly), choice.AllCount) };
        if (choice.HasPopular)
        {
            tiles.Add(Counted(new FilterTile(PopularCategory, localizer["Booking.Public.Popular"], ListAddress(PopularCategory, choice.Search, carried), choice.PopularOnly), choice.PopularCount));
        }

        // Calm over carnival (ADR 0080): the public page stopped wearing the five category accents.
        tiles.AddRange(choice.Categories.Select(c => Counted(new FilterTile(c.Id.ToString(), c.Name, ListAddress(c.Id.ToString(), choice.Search, carried), c.Id == choice.CategoryId), c.Count)));
        return new FilterTilesModel(localizer["Booking.Public.Categories"], tiles);
    }

    /// <summary>A tile with its count, and a name that says it for a screen reader ("Hair, 12 services").</summary>
    private FilterTile Counted(FilterTile tile, int count) => tile with { Count = count, CountLabel = localizer.Plural("Booking.Public.TileCount", count, tile.Label) };

    /// <summary>
    /// What a search that found nothing says and offers (ADR 0114): what was searched, in which tile, a way to clear the
    /// search that keeps the tile, and with a tile chosen a way to search everything. Null without a search.
    /// </summary>
    private SearchMiss? Miss(ServiceChoice choice, IReadOnlyList<(string Name, string? Value)> carried)
    {
        if (choice.Search is not { } search)
        {
            return null;
        }

        var within = choice.PopularOnly
            ? localizer["Booking.Public.Popular"]
            : choice.Subcategories.FirstOrDefault(c => c.Id == choice.SubcategoryId)?.Name ?? choice.Categories.FirstOrDefault(c => c.Id == choice.CategoryId)?.Name;
        return new SearchMiss(
            within is null ? localizer.Format("Booking.Public.NoMatchSearched", search) : localizer.Format("Booking.Public.NoMatchSearchedIn", search, within),
            ListAddress(Current(choice), null, carried),
            within is null ? null : ListAddress(null, search, carried));
    }

    /// <summary>
    /// The second row under a chosen category (ADR 0101): "All {category}" and one pill per subcategory on offer; null
    /// when the chosen category has none. Like the first row, a choice keeps the search and starts at page one.
    /// </summary>
    private FilterTilesModel? Subfilter(ServiceChoice choice, IReadOnlyList<(string Name, string? Value)> carried)
    {
        if (!choice.ShowSubcategoryTiles || choice.Categories.FirstOrDefault(c => c.Id == choice.CategoryId) is not { } parent)
        {
            return null;
        }

        var tiles = new List<FilterTile> { Counted(new("all", localizer.Format("Booking.Public.AllInCategory", parent.Name), ListAddress(parent.Id.ToString(), choice.Search, carried), choice.SubcategoryId is null), parent.Count) };
        tiles.AddRange(choice.Subcategories.Select(c => Counted(new FilterTile(c.Id.ToString(), c.Name, ListAddress(c.Id.ToString(), choice.Search, carried), c.Id == choice.SubcategoryId), c.Count)));
        return new FilterTilesModel(localizer.Format("Booking.Public.Subcategories", parent.Name), tiles) { IsSecondRow = true };
    }

    private SearchBoxModel Search(ServiceChoice choice, IReadOnlyList<(string Name, string? Value)> carried)
        => new(
            PublicBookingDefaults.BookPath,
            choice.Search,
            localizer["Booking.Public.SearchServices"],
            [(CategoryParameter, Current(choice)), .. carried],
            ListAddress(Current(choice), null, carried))
        {
            // Search as you type (ADR 0114): this list only, so far.
            Live = true,
        };

    private static PagerModel Pager(ServiceChoice choice, IReadOnlyList<(string Name, string? Value)> carried)
        => PagerModel.For(choice.Entries, page => ListAddress(Current(choice), choice.Search, carried, page));
}

/// <param name="Filter">The category tiles, shown when <see cref="ServiceChoice.ShowFilters"/>.</param>
public sealed record ChooseServiceViewModel(string SalonName, ServiceChoice Choice, FilterTilesModel Filter, SearchBoxModel Search, PagerModel Pager)
{
    /// <summary>What a search that found nothing says and offers (ADR 0114); null without a search.</summary>
    public SearchMiss? Miss { get; init; }

    /// <summary>"14 services": how much a list without a pager holds, for the status line (ADR 0114); null otherwise.</summary>
    public string? ResultCount { get; init; }

    /// <summary>Set while the list is adding a service to a booking already begun (ADR 0095); null on the ordinary first step.</summary>
    public AddingTo? Adding { get; init; }

    /// <summary>The second, smaller row of tiles under a chosen category with subcategories (ADR 0101); null otherwise.</summary>
    public FilterTilesModel? Subfilter { get; init; }

    /// <summary>
    /// Where a tap on a service leads: the staff step for it (ADR 0104), on its own or added to the begun booking. The
    /// step goes straight on to the times where only one person offers the service. Booking with one person (ADR 0109)
    /// goes straight to the times with them.
    /// </summary>
    public string ServicePath(Guid serviceId) => Adding?.With(serviceId) ?? Choice.With?.TimePath(serviceId) ?? $"{PublicBookingDefaults.BookPath}/{serviceId}/staff";

    /// <summary>"Show all services" after a search that found nothing: the whole list, still with the person chosen (ADR 0109).</summary>
    public string ShowAllPath => Choice.With is { } person ? PublicBookingDefaults.BookWithPath(person.StaffId) : PublicBookingDefaults.BookPath;

    /// <summary>A service already in the begun booking is not offered a second time.</summary>
    public bool Offers(Guid serviceId) => Adding is null || !Adding.Has(serviceId);

    /// <summary>
    /// The card beside the list on a wide screen (ADR 0094, "The wide screen") holds the booking so far: while a service
    /// is added to it and something of it is still bookable. Otherwise the card says nothing is chosen yet.
    /// </summary>
    public bool ShowsVisit => Adding is not null && Choice.Visit.Count > 0;

    /// <summary>What the booking so far costs: the sum of its services' prices (the cheapest where a price is "from").</summary>
    public Money VisitPrice => Choice.Visit.Count == 0 ? default : new Money(Choice.Visit.Sum(p => p.Service.Price.Amount), Choice.Visit[0].Service.Price.Currency);

    /// <summary>Some service of the booking so far costs more with some people than others (ADR 0018): the total says "from".</summary>
    public bool VisitPriceIsFrom => Choice.Visit.Any(p => p.Service.PriceIsFrom);

    /// <summary>How long the booking so far takes, its services one after another.</summary>
    public int VisitMinutes => (int)Choice.Visit.Sum(p => p.Service.Duration.TotalMinutes);
}

/// <summary>
/// The booking a service is being added to (ADR 0095), as the address describes it: its first service, the further
/// ones so far, and the answer to "who with" (a person's id or "any") so the client is not asked again.
/// </summary>
public sealed record AddingTo(Guid First, IReadOnlyList<Guid> Extras, string? Staff)
{
    public const string AddParameter = "add";
    public const string StaffParameter = "staff";

    /// <summary>The day and the time chosen on the time page, passed through as they came.</summary>
    public IReadOnlyList<(string Name, string? Value)> Kept { get; init; } = [];

    /// <summary>Everything the list has to keep in its own addresses (categories, search, pages) to stay in this mode.</summary>
    public IReadOnlyList<(string Name, string? Value)> Carried => [(AddParameter, First.ToString()), (VisitBasket.Parameter, VisitBasket.Write(Extras)), (StaffParameter, Staff), .. Kept];

    public bool Has(Guid serviceId) => serviceId == First || Extras.Contains(serviceId);

    /// <summary>The time page of the booking as it is.</summary>
    public string BackPath => TimePage(Extras);

    /// <summary>
    /// The booking with one more service at its end, at the staff step for it (ADR 0104): who does the services so far,
    /// the day and a time already tapped ride along, so the time is chosen once (ADR 0107).
    /// </summary>
    public string With(Guid serviceId)
        => ListUrl.Build($"{PublicBookingDefaults.BookPath}/{First}/staff", [.. Query([.. Extras, serviceId])]);

    private string TimePage(IEnumerable<Guid> extras) => ListUrl.Build($"{PublicBookingDefaults.BookPath}/{First}", [.. Query(extras)]);

    private IEnumerable<(string Name, string? Value)> Query(IEnumerable<Guid> extras) => [(VisitBasket.Parameter, VisitBasket.Write(extras)), (StaffParameter, Staff), .. Kept];
}

/// <summary>A search that found nothing (ADR 0114): what was searched and the ways out.</summary>
/// <param name="Searched">"You searched for “cut” in Brows.", already localized.</param>
/// <param name="ClearPath">The list without the search, the tile and the person kept.</param>
/// <param name="EverywherePath">The same search over every service when a tile narrowed it; null otherwise.</param>
public sealed record SearchMiss(string Searched, string ClearPath, string? EverywherePath);