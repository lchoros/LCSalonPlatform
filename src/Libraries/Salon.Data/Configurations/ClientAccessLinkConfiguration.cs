using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Salon.Core.Clients;

namespace Salon.Data.Configurations;

internal sealed class ClientAccessLinkConfiguration : IEntityTypeConfiguration<ClientAccessLink>
{
    public void Configure(EntityTypeBuilder<ClientAccessLink> builder)
    {
        builder.ToTable("client_access_links");
        builder.HasKey(l => l.Id);
        builder.Property(l => l.TokenHash).HasMaxLength(ClientAccessLink.TokenHashLength).IsRequired();
        builder.Property(l => l.Kind).HasConversion<int>();
        // A link is found by the hash of its secret (ADR 0113), in whichever salon: the salon's address narrows it first.
        builder.HasIndex(l => l.TokenHash).IsUnique().HasDatabaseName("ux_client_access_links_token_hash");
        // "How many links did this client ask for in the last hour", and every link of a card to take back.
        builder.HasIndex(l => new { l.TenantId, l.ClientId, l.CreatedAt }).HasDatabaseName("ix_client_access_links_client_created");
        // A link is part of the card: it goes with it.
        builder.HasOne<Client>().WithMany().HasForeignKey(l => l.ClientId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Core.Tenancy.Tenant>().WithMany().HasForeignKey(l => l.TenantId).OnDelete(DeleteBehavior.Restrict);
    }
}