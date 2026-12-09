using NodaTime;
using Salon.Core.Cqrs;
using Salon.Core.Domain;
using Salon.Core.Paging;
using Salon.Web.Framework.Lists;

namespace Salon.Web.Features.Catalog.ListServices;

/// <summary>
/// The services of the current salon (active and inactive) in the catalogue's order, narrowed by category and search
/// and cut into pages (ADR 0032). A query: no transaction, tenant required.
/// </summary>
/// <param name="CategoryId">Only this category; an id the salon does not have is ignored.</param>
/// <param name="Search">Words that must all occur in a service.</param>
/// <param name="Page">1-based; out of range moves to the nearest page.</param>
public sealed record ListServicesQuery(Guid? CategoryId = null, string? Search = null, int? Page = null) : IQuery<ServiceListPage>;

/// <param name="Services">The page of services.</param>
/// <param name="Categories">Categories that hold at least one service, in display order, for the filter.</param>
/// <param name="CategoryId">The category the list is narrowed to, when it is one the salon has.</param>
/// <param name="Search">The search as it was applied; null without one.</param>
/// <param name="TotalServices">Services before any filter; 0 shows the empty state.</param>
public sealed record ServiceListPage(
    Paged<ServiceListItem> Services,
    IReadOnlyList<ServiceCategoryOption> Categories,
    Guid? CategoryId,
    string? Search,
    int TotalServices)
{
    public const int PageSize = 24;

    /// <summary>How many services the "All" tile would list under the search (ADR 0126).</summary>
    public int AllCount { get; init; }
}

public sealed record ServiceCategoryOption(Guid Id, string Name)
{
    /// <summary>How many services the category's tile would list under the search, its subcategories' included (ADR 0126).</summary>
    public int Count { get; init; }
}

/// <param name="CategoryName">Null for the uncategorised group; the view localizes its heading.</param>
/// <param name="CategoryIsActive">False shows a badge next to the heading so the owner knows why the category is missing from the pickers.</param>
/// <param name="Services">In display order: those filed under the category itself first, then each subcategory's (ADR 0101).</param>
public sealed record ServiceGroupItem(string? CategoryName, bool CategoryIsActive, IReadOnlyList<ServiceListItem> Services)
{
    /// <summary>The smaller heading of a subcategory (ADR 0101), shown before the first of its services on the page.</summary>
    public ServiceSubgroupItem? SubheadingBefore(ServiceListItem service)
    {
        ArgumentNullException.ThrowIfNull(service);
        if (service.SubcategoryName is not { } name)
        {
            return null;
        }

        var index = Services.ToList().IndexOf(service);
        return index > 0 && Services[index - 1].SubcategoryName == name ? null : new ServiceSubgroupItem(name, service.SubcategoryIsActive);
    }
}

/// <param name="Name">The subcategory's name, shown under its parent's heading.</param>
/// <param name="IsActive">False shows a badge next to the smaller heading.</param>
public sealed record ServiceSubgroupItem(string Name, bool IsActive);

/// <summary>One row of the admin list; the price carries its currency so the view can format it for the reader.</summary>
/// <param name="CategoryName">The top-level category the service is listed under; for a service in a subcategory, its parent (ADR 0101).</param>
/// <param name="VariantGroup">The title this service shares with its sibling variants, when it is a variant.</param>
/// <param name="Photo">The address of its picture (ADR 0100); null when it has none.</param>
public sealed record ServiceListItem(
    Guid Id,
    string Name,
    Duration Duration,
    int BufferAfterMinutes,
    int ProcessingMinutes,
    Money Price,
    bool IsActive,
    string? CategoryName = null,
    bool CategoryIsActive = true,
    string? VariantGroup = null,
    string? Photo = null)
{
    /// <summary>The subcategory the service sits in, under <see cref="CategoryName"/>; null for one filed under the category itself.</summary>
    public string? SubcategoryName { get; init; }

    public bool SubcategoryIsActive { get; init; } = true;
}

/// <param name="Groups">The services of the page under their category, in display order.</param>
/// <param name="Flash">Confirmation left by the previous request (post-redirect-get), if any.</param>
public sealed record ListServicesViewModel(
    ServiceListPage Page,
    IReadOnlyList<ServiceGroupItem> Groups,
    FilterTilesModel Filter,
    SearchBoxModel Search,
    PagerModel Pager,
    string? Flash);