using NodaTime;
using Salon.Core.Events;

namespace Salon.Core.Appointments.Events;

/// <summary>
/// Raised when a no-show marked by mistake was taken back (ADR 0161): the visit holds its time again. Whoever acts on
/// <see cref="AppointmentNoShow"/> has to act on this too.
/// </summary>
public sealed record AppointmentNoShowUndone(Guid AppointmentId, Guid TenantId, Instant At, AppointmentStatus Status) : IEvent;
