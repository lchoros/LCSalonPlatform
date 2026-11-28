using Salon.Core.Domain;
using Salon.Core.Tenancy;

namespace Salon.Core.Catalog;

/// <summary>
/// A heading the salon groups its services under ("Hair", "Nails"), ADR 0013. Tenant-owned. A service points at a
/// category through <see cref="Service.CategoryId"/>; deleting a category leaves its services uncategorised (SetNull).
/// An inactive category disappears from the pickers but keeps grouping the services that still reference it.
/// Two levels (ADR 0101): a category with a <see cref="ParentId"/> is a subcategory ("Hair" → "Women") and its parent
/// is always a top-level category; <see cref="CategoryTree"/> holds the rules.
/// </summary>
public class ServiceCategory : BaseEntity, ITenantEntity
{
    public const int NameMaxLength = 100;

    public Guid TenantId { get; set; }

    public required string Name { get; set; }

    public int SortOrder { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>
    /// The top-level category this one sits under (ADR 0101); null for a top-level category. Restrict on delete: a
    /// parent cannot be removed while it still holds subcategories.
    /// </summary>
    public Guid? ParentId { get; set; }

    public bool IsSubcategory => ParentId is not null;
}