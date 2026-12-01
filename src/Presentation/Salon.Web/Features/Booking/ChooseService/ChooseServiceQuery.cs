using NodaTime;
using Salon.Core.Cqrs;
using Salon.Core.Domain;
using Salon.Core.Paging;

namespace Salon.Web.Features.Booking.ChooseService;

/// <summary>
/// Step 1 of the public booking flow (ADR 0014, ADR 0032): the salon's active services as list entries, a service on
/// its own or a group of variants, filtered by category and search and cut into pages. A query: tenant required, no
/// transaction.
/// </summary>
/// <param name="CategoryId">Only this category (with its subcategories) or only this subcategory (ADR 0101); an id the salon does not have is ignored.</param>
/// <param name="Search">Words that must all occur in a service.</param>
/// <param name="Page">1-based; out of range moves to the nearest page.</param>
public sealed record ChooseServiceQuery(Guid? CategoryId = null, string? Search = null, int? Page = null, bool Popular = false) : IQuery<ServiceChoice>;

/// <param name="Entries">The page of entries, in the catalogue's order.</param>
/// <param name="Categories">Top-level categories that have at least one active service (directly or in a subcategory), in display order, for the filter.</param>
/// <param name="CategoryId">The top-level category chosen, when it is one the salon has; see <see cref="ServiceChoice.SubcategoryId"/> for the second row.</param>
/// <param name="Search">The search as it was applied, trimmed; null without one.</param>
/// <param name="TotalServices">Active services before any filter: a short list needs no search or filter.</param>
public sealed record ServiceChoice(
    Paged<BookableEntry> Entries,
    IReadOnlyList<BookableCategory> Categories,
    Guid? CategoryId,
    string? Search,
    int TotalServices)
{
    /// <summary>More services than fit a phone screen or two: from here on the page offers search, filter and pages.</summary>
    public const int FilterThreshold = 8;

    public const int PageSize = 12;

    public bool ShowFilters => TotalServices > FilterThreshold;

    /// <summary>The salon has ticked at least one service as popular (ADR 0094): the list offers a "Popular" tile.</summary>
    public bool HasPopular { get; init; }

    /// <summary>The list is narrowed to the services the salon ticked as popular.</summary>
    public bool PopularOnly { get; init; }

    /// <summary>
    /// The second row of tiles (ADR 0101): the subcategories of the chosen category that hold an active service, in
    /// display order; empty when no category is chosen or the chosen one has none to offer.
    /// </summary>
    public IReadOnlyList<BookableCategory> Subcategories { get; init; } = [];

    /// <summary>The subcategory the list is narrowed to; <see cref="CategoryId"/> is then its parent.</summary>
    public Guid? SubcategoryId { get; init; }

    /// <summary>Some category in use has subcategories to offer, so the first row is worth showing even for one category.</summary>
    public bool HasSubcategories { get; init; }

    /// <summary>The first row of tiles is shown: there is more than one category, or "Popular", or subcategories to reach.</summary>
    public bool ShowCategoryTiles => Categories.Count > 1 || HasPopular || HasSubcategories;

    /// <summary>The second row is shown under the chosen category.</summary>
    public bool ShowSubcategoryTiles => Subcategories.Count > 0;

    /// <summary>The category the address carries: the subcategory when one is chosen, else the category.</summary>
    public Guid? ChosenCategoryId => SubcategoryId ?? CategoryId;

    public bool IsFiltered => CategoryId is not null || Search is not null || PopularOnly;
}

/// <param name="Accent">Which of the five accent colours the category carries on this page.</param>
public sealed record BookableCategory(Guid Id, string Name, int Accent);

/// <param name="CategoryName">Null for the uncategorised entries; the view localizes their heading.</param>
/// <param name="Title">The service's name, or the title its variants share.</param>
/// <param name="Services">One service, or the variants; a variant's name is its label.</param>
public sealed record BookableEntry(
    string? CategoryName,
    int Accent,
    string Title,
    bool IsVariantGroup,
    IReadOnlyList<BookableService> Services,
    Money MinPrice,
    Money MaxPrice);

/// <summary>One bookable service; the price carries its currency so the view formats it for the reader.</summary>
/// <param name="Price">The price every person who offers it charges, or the cheapest when <paramref name="PriceIsFrom"/>.</param>
/// <param name="PriceIsFrom">Staff charge differently for it, so the page says "from" (ADR 0018).</param>
public sealed record BookableService(Guid Id, string Name, string? Description, Duration Duration, Money Price, bool PriceIsFrom = false);