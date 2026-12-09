using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Salon.Core.Settings;

namespace Salon.Data.Configurations;

internal sealed class SalonPhotoConfiguration : IEntityTypeConfiguration<SalonPhoto>
{
    public void Configure(EntityTypeBuilder<SalonPhoto> builder)
    {
        builder.ToTable("salon_photos");
        builder.HasKey(p => p.Id);
        builder.Property(p => p.ContentType).HasMaxLength(SalonPhoto.ContentTypeMaxLength).IsRequired();
        builder.Property(p => p.Bytes).IsRequired();
        builder.Property(p => p.Description).HasMaxLength(SalonPhotoRules.DescriptionMaxLength).IsRequired();
        // The gallery is read in this order; the service keeps the numbers 1 to n (ADR 0117).
        builder.HasIndex(p => new { p.TenantId, p.SortOrder }).HasDatabaseName("ix_salon_photos_tenant_id_sort_order");
        builder.HasOne<Core.Tenancy.Tenant>().WithMany().HasForeignKey(p => p.TenantId).OnDelete(DeleteBehavior.Restrict);
    }
}
