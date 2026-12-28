using NodaTime;
using Salon.Core.Domain;
using Salon.Core.Tenancy;

namespace Salon.Core.Payments;

/// <summary>
/// A client asked for the money of a visit they cancelled late, and what the salon answered (ADR 0173). Tenant-owned, at
/// most one row for each appointment. It holds only what the visit and the ledger cannot say: that the client asked, and
/// that the salon keeps the money. Money given back is on the ledger, never here.
/// </summary>
public class MoneyBackRequest : BaseEntity, ITenantEntity
{
    public const int TextMaxLength = 300;

    public Guid TenantId { get; set; }

    /// <summary>The cancelled appointment the money was paid for; whose client it is says the appointment.</summary>
    public Guid AppointmentId { get; set; }

    public Instant AskedAt { get; set; }

    /// <summary>The client's own words; null when they gave none.</summary>
    public string? Reason { get; set; }

    /// <summary>When the salon decided to keep the money; null while it has not.</summary>
    public Instant? KeptAt { get; set; }

    /// <summary>The login that decided.</summary>
    public Guid? KeptByUserId { get; set; }

    /// <summary>What the salon tells the client about its decision; null when it said nothing.</summary>
    public string? KeptNote { get; set; }

    /// <summary>The words of either side stay out of any log line that prints the row.</summary>
    public override string ToString() => $"{nameof(MoneyBackRequest)} {{ AppointmentId = {AppointmentId} }}";
}