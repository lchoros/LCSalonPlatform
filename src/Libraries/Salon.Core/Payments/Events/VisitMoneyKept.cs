using NodaTime;
using Salon.Core.Events;

namespace Salon.Core.Payments.Events;

/// <summary>
/// Raised when the salon decided to keep the money a client asked for after a late cancellation (ADR 0173). The note to
/// the client stays on the request, not in the event.
/// </summary>
public sealed record VisitMoneyKept(Guid AppointmentId, Guid TenantId, Instant At) : IEvent;