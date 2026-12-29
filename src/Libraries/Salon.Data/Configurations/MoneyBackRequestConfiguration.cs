using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Salon.Core.Appointments;
using Salon.Core.Payments;

namespace Salon.Data.Configurations;

internal sealed class MoneyBackRequestConfiguration : IEntityTypeConfiguration<MoneyBackRequest>
{
    public void Configure(EntityTypeBuilder<MoneyBackRequest> builder)
    {
        builder.ToTable("money_back_requests");
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Reason).HasMaxLength(MoneyBackRequest.TextMaxLength);
        builder.Property(r => r.KeptNote).HasMaxLength(MoneyBackRequest.TextMaxLength);
        // Asked once for each appointment (ADR 0173), whatever is posted twice.
        builder.HasIndex(r => r.AppointmentId).IsUnique().HasDatabaseName("ux_money_back_requests_appointment_id");
        // Part of the visit: it goes with it.
        builder.HasOne<Appointment>().WithMany().HasForeignKey(r => r.AppointmentId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Core.Tenancy.Tenant>().WithMany().HasForeignKey(r => r.TenantId).OnDelete(DeleteBehavior.Restrict);
    }
}