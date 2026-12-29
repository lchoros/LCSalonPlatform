using NodaTime;
using Salon.Core.Domain;
using Salon.Core.Tenancy;

namespace Salon.Core.Appointments;

/// <summary>
/// One booked visit (glossary: "Wizyta"), ADR 0012. Tenant-owned. <see cref="Start"/> and <see cref="End"/> are instants;
/// the salon's zone applies only when they are shown. Price and duration are copied from the service at booking time so
/// later catalogue edits do not rewrite history. <see cref="Status"/> changes only through
/// <see cref="AppointmentStateMachine"/>, which also produces the <see cref="AppointmentStatusChange"/> row to keep.
/// Postgres refuses two active appointments of one staff member whose staff times overlap — the whole visit minus its
/// processing gap (ADR 0135) — whatever code path inserts them.
/// </summary>
public class Appointment : BaseEntity, ITenantEntity
{
    public const int NotesMaxLength = 2000;
    public const int CancellationReasonMaxLength = 500;
    public const int CurrencyLength = 3;
    public const int PublicTokenMaxLength = 64;

    public Guid TenantId { get; set; }

    /// <summary>The client (ADR 0011); a foreign key with <c>Restrict</c>, so a client with history is deactivated rather than deleted.</summary>
    public Guid ClientId { get; set; }

    public Guid StaffMemberId { get; set; }

    public Guid ServiceId { get; set; }

    public Instant Start { get; set; }

    /// <summary>Exclusive; <see cref="Start"/> plus <see cref="DurationMinutes"/>. Buffers are not part of the booked range.</summary>
    public Instant End { get; set; }

    /// <summary>
    /// Where the processing gap of this visit begins (ADR 0135): the client waits (colour develops) and the staff
    /// member is free for someone else. Written at booking from the service's processing fields and this booking's
    /// duration, and kept on the visit, so later catalogue edits do not reshape it. Null when the visit has no gap.
    /// </summary>
    public Instant? GapStart { get; set; }

    /// <summary>Where the processing gap ends; the second part of the visit begins here. Null with <see cref="GapStart"/>.</summary>
    public Instant? GapEnd { get; set; }

    public AppointmentStatus Status { get; set; } = AppointmentStatus.Booked;

    public AppointmentSource Source { get; set; }

    /// <summary>The file read-in that brought this visit over (ADR 0074); null for a visit not from a file.</summary>
    public Guid? ImportBatchId { get; set; }

    /// <summary>Operational notes ("wants the same colour as last time"); never health data.</summary>
    public string? Notes { get; set; }

    /// <summary>Price of the service when it was booked; the service row may change later.</summary>
    public decimal PriceAmount { get; set; }

    /// <summary>ISO 4217 code of <see cref="PriceAmount"/>.</summary>
    public required string Currency { get; set; }

    /// <summary>
    /// The deposit asked for when the visit was booked (ADR 0023), in <see cref="Currency"/>; 0 means none. A snapshot like
    /// the price: later changes to the rules do not rewrite it. Whether it was received is on the client's account.
    /// </summary>
    public decimal DepositAmount { get; set; }

    /// <summary>Duration of the service when it was booked.</summary>
    public int DurationMinutes { get; set; }

    /// <summary>
    /// True once the person's commission rates were copied onto the visit, when it was completed (ADR 0059). A visit
    /// completed earlier has false and earns at the person's rate of today.
    /// </summary>
    public bool CommissionRatesKept { get; set; }

    /// <summary>The person's services rate on the day the visit was completed; null when they had none.</summary>
    public decimal? ServiceCommissionPercent { get; set; }

    /// <summary>The person's products rate on the day the visit was completed; null when they had none.</summary>
    public decimal? ProductCommissionPercent { get; set; }

    public Instant CreatedAt { get; set; }

    /// <summary>The login that made the booking in the admin; null for online bookings.</summary>
    public Guid? CreatedByUserId { get; set; }

    public Instant? CancelledAt { get; set; }

    /// <summary>
    /// Whether the cancellation came inside the notice period, by the salon's policy of that moment (ADR 0173): a later
    /// change of the policy does not turn it. Null on a visit that is not cancelled, or was cancelled before this was kept.
    /// </summary>
    public bool? CancelledLate { get; set; }

    public string? CancellationReason { get; set; }

    /// <summary>
    /// Secret of the client's own link (ADR 0014, <see cref="Booking.PublicBookingToken"/>). Every booking gets one since
    /// ADR 0029; null only on appointments the salon made in the admin before that. Unique when present.
    /// </summary>
    public string? PublicToken { get; set; }

    /// <summary>
    /// Shared by the appointments of one visit booked as several services (ADR 0095): they follow one another with
    /// the same person. Null on an appointment booked alone, which is every appointment made before that decision.
    /// </summary>
    public Guid? VisitGroupId { get; set; }

    public Money Price => new(PriceAmount, Currency);

    /// <summary>The booked range, half-open.</summary>
    public Interval Interval => new(Start, End);
}