using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Salon.Core.Catalog;

namespace Salon.Data.Configurations;

internal sealed class ServicePhotoConfiguration : IEntityTypeConfiguration<ServicePhoto>
{
    public void Configure(EntityTypeBuilder<ServicePhoto> builder)
    {
        builder.ToTable("service_photos");
        builder.HasKey(p => p.Id);
        builder.Property(p => p.ContentType).HasMaxLength(ServicePhoto.ContentTypeMaxLength).IsRequired();
        builder.Property(p => p.Bytes).IsRequired();
        // One picture per service (ADR 0100): a second upload replaces the picture, it never adds one.
        builder.HasIndex(p => p.ServiceId).IsUnique().HasDatabaseName("ux_service_photos_service_id");
        // The picture belongs to the service: it goes with it.
        builder.HasOne<Service>().WithMany().HasForeignKey(p => p.ServiceId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Core.Tenancy.Tenant>().WithMany().HasForeignKey(p => p.TenantId).OnDelete(DeleteBehavior.Restrict);
    }
}