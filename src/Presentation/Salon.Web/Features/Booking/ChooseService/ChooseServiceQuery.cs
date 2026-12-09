using NodaTime;
using Salon.Core.Cqrs;
using Salon.Core.Domain;
using Salon.Core.Paging;
using Salon.Core.Staff;
using Salon.Web.Framework.Booking;
using Salon.Web.Framework.Ui;

namespace Salon.Web.Features.Booking.ChooseService;

/// <summary>
/// Step 1 of the public booking flow (ADR 0014, ADR 0032): the salon's active services as list entries, a service on
/// its own or a group of variants, filtered by category and search and cut into pages. A query: tenant required, no
/// transaction.
/// </summary>
/// <param name="CategoryId">Only this category (with its subcategories) or only this subcategory (ADR 0101); an id the salon does not have is ignored.</param>
/// <param name="Search">Words that must all occur in a service.</param>
/// <param name="Page">1-based; out of range moves to the nearest page.</param>
/// <param name="Visit">
/// The services of a booking already begun, in their order, and who does each, while the list adds another (ADR 0095,
/// ADR 0096): a wide screen shows them in a card beside the list (ADR 0094, "The wide screen"). Null on the ordinary
/// first step.
/// </param>
/// <param name="StaffId">
/// "Book with Anna" (ADR 0109): only what this person offers, at their own price. An id that is not an active, bookable
/// person of this salon narrows nothing.
/// </param>
public sealed record ChooseServiceQuery(Guid? CategoryId = null, string? Search = null, int? Page = null, bool Popular = false, IReadOnlyList<VisitPick>? Visit = null, Guid? StaffId = null) : IQuery<ServiceChoice>;

/// <summary>One service of a booking already begun, as the address says it.</summary>
/// <param name="Staff">Who does it: a person's id, "any" for anyone available, or null where nothing is said yet (ADR 0096).</param>
public sealed record VisitPick(Guid ServiceId, string? Staff);

/// <summary>One service of a booking already begun, as the card beside the list shows it.</summary>
/// <param name="Person">The name of the person chosen for it; null for "anyone available" and where nothing is said yet.</param>
/// <param name="Anyone">"Anyone available" was the answer.</param>
public sealed record VisitPart(BookableService Service, string? Person, bool Anyone);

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

    /// <summary>
    /// A chosen category shown under the headings of its subcategories (ADR 0114) fits one page up to this many
    /// entries, so a client sees the whole of it; above it pages of <see cref="PageSize"/> come back.
    /// </summary>
    public const int WholeCategoryLimit = 40;

    public bool ShowFilters => TotalServices > FilterThreshold;

    /// <summary>
    /// The page's entries in runs under their headings (ADR 0114): one run without a heading, or for a chosen category
    /// with subcategories its own services first and then one run per subcategory. Empty when nothing is listed.
    /// </summary>
    public IReadOnlyList<BookableSection> Sections { get; init; } = [];

    /// <summary>What "All" holds under the current search and person (ADR 0114), whichever tile is chosen.</summary>
    public int AllCount { get; init; }

    /// <summary>What "Popular" holds under the current search and person (ADR 0114).</summary>
    public int PopularCount { get; init; }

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

    /// <summary>
    /// The services of the booking being added to, in its order, priced as the list prices them, with who does each; a
    /// service that is not bookable any more is left out. Empty on the ordinary first step.
    /// </summary>
    public IReadOnlyList<VisitPart> Visit { get; init; } = [];

    /// <summary>The person the list is narrowed to (ADR 0109); null for the whole list.</summary>
    public BookingWith? With { get; init; }
}

/// <summary>"Book with Anna" from the team page (ADR 0109): the one person the list is narrowed to.</summary>
public sealed record BookingWith(Guid StaffId, string Name)
{
    /// <summary>"Anna" for "Booking with Anna".</summary>
    public string FirstName => StaffProfileRules.FirstName(Name);

    /// <summary>What the list keeps in its own addresses (search, tiles, pages) to stay narrowed.</summary>
    public IReadOnlyList<(string Name, string? Value)> Carried => [(PublicBookingDefaults.StaffParameter, StaffId.ToString())];

    /// <summary>The time page of a service with this person: the staff step (ADR 0104) has nothing left to ask.</summary>
    public string TimePath(Guid serviceId) => $"{PublicBookingDefaults.BookPath}/{serviceId}?{PublicBookingDefaults.StaffParameter}={StaffId}";
}

/// <param name="Accent">Which of the five accent colours the category carries on this page.</param>
public sealed record BookableCategory(Guid Id, string Name, int Accent)
{
    /// <summary>The entries its tile holds under the current search and person (ADR 0114), whichever tile is chosen.</summary>
    public int Count { get; init; }
}

/// <summary>A run of entries on the page (ADR 0114).</summary>
/// <param name="Heading">The subcategory's name over the run; null for a run without a heading.</param>
public sealed record BookableSection(string? Heading, IReadOnlyList<BookableEntry> Entries);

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

    /// <summary>
    /// Which variation of the salon's colour the row's letter tile wears without a picture (ADR 0133), 1 to <see cref="ServiceTint.Count"/>:
    /// its category's, so the rows of one category share it; its own title's without a category.
    /// </summary>
    public int Tint { get; init; } = 1;
}

/// <summary>One bookable service; the price carries its currency so the view formats it for the reader.</summary>
/// <param name="Price">The price every person who offers it charges, or the cheapest when <paramref name="PriceIsFrom"/>.</param>
/// <param name="PriceIsFrom">Staff charge differently for it, so the page says "from" (ADR 0018).</param>
/// <param name="Photo">The address of its picture (ADR 0100); null when it has none.</param>
public sealed record BookableService(Guid Id, string Name, string? Description, Duration Duration, Money Price, bool PriceIsFrom = false, string? Photo = null);