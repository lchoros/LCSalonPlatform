using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Salon.Core.Identity;

namespace Salon.Data.Configurations;

internal sealed class StaffLoginLinkConfiguration : IEntityTypeConfiguration<StaffLoginLink>
{
    public void Configure(EntityTypeBuilder<StaffLoginLink> builder)
    {
        builder.ToTable("staff_login_links");
        builder.HasKey(l => l.Id);
        builder.Property(l => l.TokenHash).HasMaxLength(StaffLoginLink.TokenHashLength).IsRequired();
        builder.Property(l => l.Purpose).HasConversion<int>();
        // A link is found by the hash of its secret (ADR 0145), through the salon's filter.
        builder.HasIndex(l => l.TokenHash).IsUnique().HasDatabaseName("ux_staff_login_links_token_hash");
        // "How many reset links did this login get in the last hour", and the open ones to take back.
        builder.HasIndex(l => new { l.TenantId, l.UserId, l.CreatedAt }).HasDatabaseName("ix_staff_login_links_user_created");
        // A link belongs to its login: it goes with it.
        builder.HasOne<User>().WithMany().HasForeignKey(l => l.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Core.Tenancy.Tenant>().WithMany().HasForeignKey(l => l.TenantId).OnDelete(DeleteBehavior.Restrict);
    }
}