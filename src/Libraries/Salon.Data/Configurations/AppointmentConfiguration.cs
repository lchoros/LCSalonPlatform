using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Salon.Core.Appointments;
using Salon.Core.Catalog;
using Salon.Core.Clients;
using Salon.Core.Staff;

namespace Salon.Data.Configurations;

internal sealed class AppointmentConfiguration : IEntityTypeConfiguration<Appointment>
{
    public void Configure(EntityTypeBuilder<Appointment> builder)
    {
        builder.ToTable("appointments");
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Start).HasColumnName("start_at");
        builder.Property(a => a.End).HasColumnName("end_at");
        // The processing gap of the visit (ADR 0135): the staff member is free between them. Null when there is no gap.
        builder.Property(a => a.GapStart).HasColumnName("gap_start_at");
        builder.Property(a => a.GapEnd).HasColumnName("gap_end_at");
        builder.Property(a => a.Status).HasConversion<int>();
        builder.Property(a => a.Source).HasConversion<int>();
        // The undo of a diary import (ADR 0074) asks "the visits of this read-in".
        builder.HasIndex(a => new { a.TenantId, a.ImportBatchId }).HasFilter("import_batch_id IS NOT NULL");
        builder.Property(a => a.Notes).HasMaxLength(Appointment.NotesMaxLength);
        builder.Property(a => a.PriceAmount).HasPrecision(10, 2);
        builder.Property(a => a.DepositAmount).HasPrecision(10, 2).HasDefaultValue(0m);
        // The person's commission rates on the day the visit was completed (ADR 0059).
        builder.Property(a => a.ServiceCommissionPercent).HasPrecision(5, 2);
        builder.Property(a => a.ProductCommissionPercent).HasPrecision(5, 2);
        builder.Property(a => a.Currency).HasMaxLength(Appointment.CurrencyLength).IsRequired();
        builder.Property(a => a.CancellationReason).HasMaxLength(Appointment.CancellationReasonMaxLength);
        builder.Property(a => a.PublicToken).HasMaxLength(Appointment.PublicTokenMaxLength);
        // The cancel link resolves by token alone (ADR 0014); the tenant filter still applies on top.
        builder.HasIndex(a => a.PublicToken).IsUnique().HasFilter("public_token IS NOT NULL");
        builder.Ignore(a => a.Price);
        builder.Ignore(a => a.Interval);
        // The client card lists its visits; ADR 0012 added the FK once the clients slice (ADR 0011) was merged.
        // The appointments of one visit booked as several services (ADR 0095).
        builder.HasIndex(a => new { a.TenantId, a.VisitGroupId }).HasFilter("visit_group_id IS NOT NULL");
        builder.HasIndex(a => new { a.TenantId, a.ClientId });
        // The day view and the availability engine both ask "this person's appointments in this window".
        builder.HasIndex(a => new { a.TenantId, a.StaffMemberId, a.Start });
        // The exclusion constraint (no two active appointments of one person overlap in their staff time, ADR 0135) is raw SQL in the migrations.
        builder.HasOne<Client>().WithMany().HasForeignKey(a => a.ClientId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StaffMember>().WithMany().HasForeignKey(a => a.StaffMemberId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Service>().WithMany().HasForeignKey(a => a.ServiceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Core.Tenancy.Tenant>().WithMany().HasForeignKey(a => a.TenantId).OnDelete(DeleteBehavior.Restrict);
    }
}