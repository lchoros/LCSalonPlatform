using NodaTime;
using Salon.Core.Events;

namespace Salon.Core.Payments.Events;

/// <summary>
/// Raised when money for a cancelled visit was recorded as given back (ADR 0173): its deposit, or a part of what was
/// paid. <see cref="EntryId"/> is the ledger's line, which says how much.
/// </summary>
public sealed record VisitMoneyGivenBack(Guid AppointmentId, Guid TenantId, Guid EntryId, Instant At) : IEvent;