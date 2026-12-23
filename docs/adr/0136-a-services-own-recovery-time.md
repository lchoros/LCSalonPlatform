# 0136. A service's own recovery time

Status: Decided — owner may veto
Date: 2026-12-23
Issue: the follow-up ADR 0135 found. `Service.BufferAfterMinutes` ("Clean-up time after the service", the glossary's
"przerwa techniczna", the old system's "recovery time") is on the service form. Its hint promises that the staff member
stays busy for that long after the client leaves. Availability only ever used the salon-wide
`BookingSettings.BufferAfterMinutes`, which has no screen and is 0. So a salon could type 15 minutes on its nails, and
the next client would still be offered the minute the nails end.

## Decision

- After each visit, or each part of a visit of several services (ADR 0095), the person keeps free the **longer** of
  the salon's buffer and that service's own recovery time (`ServiceRules.RecoveryMinutes`). Not both: it is the same
  clearing up, and adding them would keep a person idle for time nobody asked for.
- This holds in every direction the engine looks:
  - after visits already booked, by their own service;
  - after a time kept for a waiting client (ADR 0065), by the service it is kept for;
  - after the visit being offered. A visit of several services that one person does in one go keeps the longest
    recovery time of its services after its end. A visit shared between people keeps each part's own time after that part.
- The recovery time must end within working hours, as the salon's buffer already had to. A 45-minute service with 15
  minutes to clear up is last offered at 16:00 in a day that ends at 17:00.
- It follows the service as it is now. Changing a service's recovery time changes what is offered around visits already
  booked; the visits themselves do not move.
- Nothing in the database changes. The recovery time is not part of the booked range, so the double-booking rule
  (ADR 0135 step 2) does not see it. As with the salon's buffer, the desk's own checks and the engine keep it.
- A visit's processing gap is unchanged: the recovery time comes after the visit's end, not after its first part.

## Consequences

- A salon that set recovery times on its services gets them, online and at the desk. The demo salon's services set
  none, so the demo does not change.
- A visit already booked inside another's new recovery time stays where it is. Only new offers and bookings respect it.
- When "prep time" before a service comes (ADR 0135 follow-up), it can use the same per-service rule, before the visit.
