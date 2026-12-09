using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Salon.Core.Settings;

namespace Salon.Data.Configurations;

internal sealed class SalonLogoConfiguration : IEntityTypeConfiguration<SalonLogo>
{
    public void Configure(EntityTypeBuilder<SalonLogo> builder)
    {
        builder.ToTable("salon_logos");
        builder.HasKey(l => l.Id);
        builder.Property(l => l.ContentType).HasMaxLength(SalonLogo.ContentTypeMaxLength).IsRequired();
        builder.Property(l => l.Bytes).IsRequired();
        // One logo per salon (ADR 0132): a new one replaces it. The tenant index every tenant table has is this one, made unique.
        builder.HasIndex(l => l.TenantId).IsUnique();
        builder.HasOne<Core.Tenancy.Tenant>().WithMany().HasForeignKey(l => l.TenantId).OnDelete(DeleteBehavior.Restrict);
    }
}