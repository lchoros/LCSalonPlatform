using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Salon.Core.Clients;

namespace Salon.Data.Configurations;

internal sealed class ClientLoginConfiguration : IEntityTypeConfiguration<ClientLogin>
{
    public void Configure(EntityTypeBuilder<ClientLogin> builder)
    {
        builder.ToTable("client_logins");
        builder.HasKey(l => l.Id);
        builder.Property(l => l.PasswordHash).HasMaxLength(ClientLogin.PasswordHashMaxLength).IsRequired();
        // One password for each card (ADR 0159).
        builder.HasIndex(l => l.ClientId).IsUnique().HasDatabaseName("ux_client_logins_client_id");
        // The password is part of the card: it goes with it.
        builder.HasOne<Client>().WithMany().HasForeignKey(l => l.ClientId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Core.Tenancy.Tenant>().WithMany().HasForeignKey(l => l.TenantId).OnDelete(DeleteBehavior.Restrict);
    }
}
