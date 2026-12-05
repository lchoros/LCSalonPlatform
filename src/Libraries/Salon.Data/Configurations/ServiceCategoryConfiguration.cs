using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Salon.Core.Catalog;

namespace Salon.Data.Configurations;

internal sealed class ServiceCategoryConfiguration : IEntityTypeConfiguration<ServiceCategory>
{
    public void Configure(EntityTypeBuilder<ServiceCategory> builder)
    {
        // A category is never its own parent; two levels only (ADR 0101) is a rule of the code, a check cannot see other rows.
        builder.ToTable("service_categories", t => t.HasCheckConstraint("ck_service_categories_not_own_parent", "parent_id IS NULL OR parent_id <> id"));
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Name).HasMaxLength(ServiceCategory.NameMaxLength).IsRequired();
        // Unique among siblings (ADR 0101): "Colour" may sit under "Hair" and under "Men" both. Top-level categories are
        // the siblings of a null parent, so nulls count as equal. The validators refuse a duplicate case-insensitively
        // before this fires; the index is the backstop.
        builder.HasIndex(c => new { c.TenantId, c.ParentId, c.Name }).IsUnique().AreNullsDistinct(false);
        builder.HasIndex(c => new { c.TenantId, c.SortOrder });
        builder.HasIndex(c => c.ParentId);
        builder.HasOne<Core.Tenancy.Tenant>().WithMany().HasForeignKey(c => c.TenantId).OnDelete(DeleteBehavior.Restrict);
        // Restrict: a parent cannot be deleted from under its subcategories.
        builder.HasOne<ServiceCategory>().WithMany().HasForeignKey(c => c.ParentId).OnDelete(DeleteBehavior.Restrict);
    }
}