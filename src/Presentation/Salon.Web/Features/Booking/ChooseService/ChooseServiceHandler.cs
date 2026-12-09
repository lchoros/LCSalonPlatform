using Microsoft.EntityFrameworkCore;
using NodaTime;
using Salon.Core.Catalog;
using Salon.Core.Cqrs;
using Salon.Core.Domain;
using Salon.Core.Paging;
using Salon.Core.Staff;
using Salon.Data;
using Salon.Services.Catalog;
using Salon.Web.Framework.Booking;
using Salon.Web.Framework.Ui;

namespace Salon.Web.Features.Booking.ChooseService;

/// <summary>
/// Reads through the tenant filter only; inactive services are not bookable and stay out. Filtering, grouping into
/// entries and paging happen in memory with <see cref="ServiceCatalogue"/>: a salon has tens of services, not thousands.
/// </summary>
public sealed class ChooseServiceHandler(SalonDbContext db, IServiceOfferingResolver offerings, IServicePhotoService photos) : IRequestHandler<ChooseServiceQuery, ServiceChoice>
{
    /// <summary>The number of accent colours the stylesheet defines (<c>.accent-1</c> to <c>.accent-5</c>).</summary>
    public const int Accents = 5;

    public async Task<ServiceChoice> HandleAsync(ChooseServiceQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var services = await db.Services.AsNoTracking().Where(s => s.IsActive).ToListAsync(cancellationToken);

        // "Book with Anna" (ADR 0109): only what she offers (ADR 0018), at her own price and length. The tenant filter
        // keeps another salon's people out; someone inactive or not taking bookings narrows nothing either.
        var person = request.StaffId is { } staffId
            ? await db.StaffMembers.AsNoTracking()
                .Where(s => s.Id == staffId && s.IsActive && s.IsBookable)
                .Select(s => new BookingWith(s.Id, s.DisplayName))
                .FirstOrDefaultAsync(cancellationToken)
            : null;
        var own = person is null
            ? null
            : await db.StaffServiceOverrides.AsNoTracking().Where(o => o.StaffMemberId == person.StaffId).ToDictionaryAsync(o => o.ServiceId, cancellationToken);
        if (own is not null)
        {
            services = [.. services.Where(s => ServiceRules.IsOffered(own.GetValueOrDefault(s.Id)))];
        }

        var categories = await db.ServiceCategories.AsNoTracking().ToListAsync(cancellationToken);
        var search = string.IsNullOrWhiteSpace(request.Search) ? null : string.Join(' ', ServiceCatalogue.Words(request.Search));

        // What every tile holds under this search and person, whichever tile is chosen (ADR 0114): one pass over the
        // services already read, no query per tile, and nothing priced for it.
        var popular = services.Where(s => s.IsPopular).ToList();
        var counts = CatalogueCounts.Count(ServiceCatalogue.Entries(services, categories, null, search));
        var popularCount = popular.Count == 0 ? 0 : ServiceCatalogue.Entries(popular, categories, null, search).Count;

        // Top-level categories in use, in display order (ADR 0101); each keeps its colour whatever the filter, so a tile
        // and its cards match, and a subcategory wears its parent's.
        var groups = ServiceGrouping.Group(services, categories);
        var inUse = CategoryFilter.For(groups, categories, null).Tops
            .Select((c, index) => new BookableCategory(c.Id, c.Name, (index % Accents) + 1) { Count = counts.For(c.Id) })
            .ToList();
        var accents = groups.Where(g => g.Top is not null).ToDictionary(g => g.Category!.Id, g => inUse.Single(c => c.Id == g.Top!.Id).Accent);

        // The owner's pick (ADR 0094): "Popular" narrows the list to the services the salon ticked, across categories.
        var hasPopular = popular.Count > 0;
        var popularOnly = request.Popular && hasPopular;
        // A category, or a subcategory that also chooses its parent (ADR 0101); an id the list cannot offer chooses less.
        var filter = CategoryFilter.For(groups, categories, popularOnly ? null : request.CategoryId);
        var categoryId = filter.NarrowTo;
        var listed = ServiceCatalogue.Entries(popularOnly ? popular : services, categories, categoryId, search);
        // A category chosen with subcategories to offer, and none of them chosen, is shown under their headings (ADR
        // 0114), all of it on one page while it is not long.
        var bySubcategory = filter.Top is not null && filter.Subcategory is null && filter.Subcategories.Count > 0;
        var pageSize = bySubcategory && listed.Count <= ServiceChoice.WholeCategoryLimit ? ServiceChoice.WholeCategoryLimit : ServiceChoice.PageSize;
        // The page is cut first and only its services are priced (ADR 0103): a tile or a page shows twelve entries (or
        // the one page of a category under its headings), so the staff prices of the rest of the catalogue are not read.
        var page = Pages.Cut(listed, request.Page, pageSize);

        // What the people who offer a service charge for it (ADR 0018): one price when they agree, "from" the cheapest when not.
        // The services of the booking being added to are priced too: the card beside the list shows them (ADR 0094).
        var priced = page.Items.SelectMany(e => e.Services).Select(s => s.Id).Concat((request.Visit ?? []).Select(p => p.ServiceId)).Distinct().ToList();
        var spans = await offerings.PriceSpansAsync(priced, cancellationToken);
        PriceSpan Span(Service s) => own is null
            ? spans.GetValueOrDefault(s.Id, new PriceSpan(s.Price, s.Price))
            : new PriceSpan(ServiceRules.EffectivePrice(s, own.GetValueOrDefault(s.Id)), ServiceRules.EffectivePrice(s, own.GetValueOrDefault(s.Id)));
        Duration Length(Service s) => own is null ? s.Duration : ServiceRules.EffectiveDuration(s, own.GetValueOrDefault(s.Id));
        // Which services have a picture (ADR 0100): the versions in one query, never the bytes.
        var versions = await photos.VersionsAsync(cancellationToken);
        BookableService Bookable(Service s, string name) => new(s.Id, name, s.Description, Length(s), new Money(Span(s).Min, s.Currency), Span(s).IsRange, ServicePhotoAddress.For(s.Id, versions));

        var visit = await VisitAsync(request.Visit ?? [], services, Bookable, cancellationToken);
        BookableEntry Entry(CatalogueEntry e) => new(
            e.Category?.Name,
            e.Category is { } category ? accents[category.Id] : 0,
            e.Title,
            e.IsVariantGroup,
            e.Services.Select(s => Bookable(s, e.IsVariantGroup ? s.VariantLabel ?? s.Name : s.Name)).ToList(),
            new Money(e.Services.Min(s => Span(s).Min), e.Services[0].Currency),
            new Money(e.Services.Max(s => Span(s).Max), e.Services[0].Currency))
        {
            // Which variation of the salon's colour the letter tile wears (ADR 0133): its category's, so a category reads as a group.
            Tint = ServiceTint.For(e.Category?.Name, e.Title),
        };
        var sections = (bySubcategory ? CatalogueSections.BySubcategory(page.Items) : CatalogueSections.Whole(page.Items))
            .Select(s => new BookableSection(s.Subcategory?.Name, [.. s.Entries.Select(Entry)]))
            .ToList();
        var entries = sections.SelectMany(s => s.Entries).ToList();

        return new ServiceChoice(new Paged<BookableEntry>(entries, page.Page, page.PageSize, page.Total), inUse, filter.Top?.Id, search, services.Count)
        {
            Sections = sections,
            AllCount = counts.Total,
            PopularCount = popularCount,
            HasPopular = hasPopular,
            PopularOnly = popularOnly,
            Subcategories = [.. filter.Subcategories.Select(c => new BookableCategory(c.Id, c.Name, accents[c.Id]) { Count = counts.For(c.Id) })],
            SubcategoryId = filter.Subcategory?.Id,
            Visit = visit,
            HasSubcategories = inUse.Any(top => CategoryFilter.For(groups, categories, top.Id).Subcategories.Count > 0),
            With = person,
        };
    }

    /// <summary>
    /// What the booking being added to holds so far (ADR 0095, ADR 0096), for the card beside the list on a wide screen:
    /// each service still bookable, in order, with who does it. A chosen person who offers the service gives its own
    /// price and length, as the time page shows them; "anyone" and no answer keep the list's price. A person who is not
    /// bookable is no answer, as on the time page.
    /// </summary>
    private async Task<List<VisitPart>> VisitAsync(IReadOnlyList<VisitPick> picks, List<Service> services, Func<Service, string, BookableService> bookable, CancellationToken cancellationToken)
    {
        var byId = services.ToDictionary(s => s.Id);
        var kept = picks.Where(p => byId.ContainsKey(p.ServiceId)).ToList();
        if (kept.Count == 0)
        {
            return [];
        }

        var asked = kept.Select(p => Guid.TryParse(p.Staff, out var id) ? id : Guid.Empty).Where(id => id != Guid.Empty).Distinct().ToList();
        var people = asked.Count == 0
            ? []
            : await db.StaffMembers.AsNoTracking()
                .Where(s => asked.Contains(s.Id) && s.IsActive && s.IsBookable)
                .ToDictionaryAsync(s => s.Id, s => s.DisplayName, cancellationToken);

        var parts = new List<VisitPart>();
        foreach (var pick in kept)
        {
            var service = byId[pick.ServiceId];
            var listed = bookable(service, service.Name);
            if (Guid.TryParse(pick.Staff, out var personId) && people.TryGetValue(personId, out var name))
            {
                var offering = await offerings.ResolveAsync(service.Id, personId, cancellationToken);
                parts.Add(offering.Offers
                    ? new VisitPart(listed with { Price = new Money(offering.Price, offering.Currency), PriceIsFrom = false, Duration = offering.Duration }, name, false)
                    : new VisitPart(listed, null, false));
                continue;
            }

            parts.Add(new VisitPart(listed, null, pick.Staff == PublicBookingDefaults.AnyStaff));
        }

        return parts;
    }
}