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
/// <param name="CategoryId">Only this category; an id the salon does not have is ignored.</param>
/// <param name="Search">Words that must all occur in a service.</param>
/// <param name="Page">1-based; out of range moves to the nearest page.</param>
public sealed record ChooseServiceQuery(Guid? CategoryId = null, string? Search = null, int? Page = null, bool Popular = false) : IQuery<ServiceChoice>;

/// <param name="Entries">The page of entries, in the catalogue's order.</param>
/// <param name="Categories">Categories that have at least one active service, in display order, for the filter.</param>
/// <param name="CategoryId">The category the list is narrowed to, when it is one the salon has.</param>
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
    Money MaxPrice)
{
    /// <summary>The picture of the row (ADR 0100): the service's own, or for options of one service the first option's that has one; null shows the letter.</summary>
    public string? Photo => Services.Select(s => s.Photo).FirstOrDefault(p => p is not null);
}

/// <summary>One bookable service; the price carries its currency so the view formats it for the reader.</summary>
/// <param name="Price">The price every person who offers it charges, or the cheapest when <paramref name="PriceIsFrom"/>.</param>
/// <param name="PriceIsFrom">Staff charge differently for it, so the page says "from" (ADR 0018).</param>
/// <param name="Photo">The address of its picture (ADR 0100); null when it has none.</param>
public sealed record BookableService(Guid Id, string Name, string? Description, Duration Duration, Money Price, bool PriceIsFrom = false, string? Photo = null);