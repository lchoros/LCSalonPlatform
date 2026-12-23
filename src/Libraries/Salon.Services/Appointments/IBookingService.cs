using NodaTime;
using Salon.Core.Appointments;
using Salon.Services.Availability;

namespace Salon.Services.Appointments;

/// <summary>
/// Books appointments and moves them through their life cycle (ADR 0012). Every change goes through
/// <see cref="AppointmentStateMachine"/>, writes a status-history row and publishes an event through the outbox. Called
/// from a command, all of it shares the pipeline's transaction (ADR 0003).
/// </summary>
public interface IBookingService
{
    /// <summary>
    /// Re-checks that <see cref="BookAppointmentRequest.Start"/> is a bookable slot for that service and staff member on
    /// that day, snapshots price and duration, inserts the appointment and its first status change and publishes
    /// <see cref="Core.Appointments.Events.AppointmentBooked"/>. Throws <see cref="SlotNoLongerAvailableException"/> when the
    /// slot is not offered any more or Postgres refuses the overlap (another booking won the race).
    /// </summary>
    Task<Appointment> BookAsync(BookAppointmentRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Books one visit of several services (ADR 0095): they follow one another from <see cref="BookVisitRequest.Start"/>
    /// with the one person, who has to offer every one of them. Each service becomes an appointment of its own with its
    /// own price, duration and deposit, all sharing one <see cref="Appointment.VisitGroupId"/>; the visit is booked whole
    /// or not at all. With one service this is <see cref="BookAsync"/> and no group is made. Returned in order.
    /// </summary>
    Task<IReadOnlyList<Appointment>> BookVisitAsync(BookVisitRequest request, CancellationToken cancellationToken = default);

    Task<Appointment> ConfirmAsync(Guid appointmentId, Guid? byUserId = null, CancellationToken cancellationToken = default);

    Task<Appointment> MarkArrivedAsync(Guid appointmentId, Guid? byUserId = null, CancellationToken cancellationToken = default);

    Task<Appointment> CompleteAsync(Guid appointmentId, Guid? byUserId = null, CancellationToken cancellationToken = default);

    Task<Appointment> MarkNoShowAsync(Guid appointmentId, Guid? byUserId = null, CancellationToken cancellationToken = default);

    /// <summary><paramref name="byClient"/> picks <see cref="AppointmentStatus.CancelledByClient"/> or <see cref="AppointmentStatus.CancelledBySalon"/>.</summary>
    Task<Appointment> CancelAsync(Guid appointmentId, bool byClient, string? reason, Guid? byUserId = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Moves an active appointment to <paramref name="newStart"/> with <paramref name="staffMemberId"/> (ADR 0016). The slot
    /// is re-checked through the availability engine with the appointment itself not counted as busy; the duration and
    /// price snapshot stay as booked. Writes a status-change row (<c>To</c> = the current status, reason
    /// <see cref="MoveReason"/>) and publishes <see cref="Core.Appointments.Events.AppointmentMoved"/>. Throws
    /// <see cref="AppointmentNotFoundException"/>, <see cref="AppointmentNotActiveException"/> for a finished or cancelled
    /// visit, <see cref="SlotNoLongerAvailableException"/> when the slot is not offered or Postgres refuses the overlap.
    /// <paramref name="audience"/> says who moves it, and so whether a processing gap counts as free (ADR 0135); the
    /// default follows the salon's own setting.
    /// </summary>
    Task<Appointment> MoveAsync(Guid appointmentId, Guid staffMemberId, Instant newStart, Guid? byUserId = null, GapAudience audience = GapAudience.Online, CancellationToken cancellationToken = default);

    /// <summary>
    /// Makes the processing gap of one active visit <paramref name="gapMinutes"/> long (ADR 0135 step 5): the gap starts
    /// where it did, and the second part and the visit's end move later or earlier with it. Checked like a move, through
    /// <see cref="IAvailabilityService.CanHoldAsync"/> as the desk; the price stays as booked. Writes a history row
    /// (<see cref="AppointmentGapRules.ChangedReason"/>) and publishes nothing: nobody is texted. Throws
    /// <see cref="ArgumentOutOfRangeException"/> for a length outside <see cref="AppointmentGapRules.LengthChoices"/>,
    /// <see cref="AppointmentNotFoundException"/>, <see cref="AppointmentNotActiveException"/>,
    /// <see cref="InvalidOperationException"/> for a visit with no gap, and <see cref="SlotNoLongerAvailableException"/>
    /// when the person is not free for the new length.
    /// </summary>
    Task<Appointment> ChangeGapAsync(Guid appointmentId, int gapMinutes, Guid? byUserId = null, CancellationToken cancellationToken = default);

    /// <summary>The active (booked, confirmed, arrived) appointments starting on <paramref name="day"/> in the salon's zone, ordered by start.</summary>
    Task<IReadOnlyList<Appointment>> GetDayAsync(LocalDate day, CancellationToken cancellationToken = default);

    /// <summary>The <see cref="AppointmentStatusChange.Reason"/> written by <see cref="MoveAsync"/>.</summary>
    public const string MoveReason = "Moved";
}

/// <summary>What a booking needs; the client is referenced by id only (ADR 0011 owns the client record).</summary>
public sealed record BookAppointmentRequest(
    Guid ClientId,
    Guid StaffMemberId,
    Guid ServiceId,
    Instant Start,
    AppointmentSource Source,
    string? Notes = null,
    Guid? ByUserId = null);

/// <summary>What a visit of several services needs: the services in the order they are done, who does them, one start.</summary>
public sealed record BookVisitRequest(
    Guid ClientId,
    Guid StaffMemberId,
    IReadOnlyList<Guid> ServiceIds,
    Instant Start,
    AppointmentSource Source,
    string? Notes = null,
    Guid? ByUserId = null)
{
    /// <summary>
    /// Who does each service, in the order of <see cref="ServiceIds"/> (ADR 0096); empty or null means
    /// <see cref="StaffMemberId"/> does them all.
    /// </summary>
    public IReadOnlyList<Guid>? StaffMemberIds { get; init; }
}