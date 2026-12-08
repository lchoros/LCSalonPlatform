# 0107. The time is chosen once, for the whole visit

Status: Decided — owner may veto
Date: 2026-12-08
Issue: the owner — "what I do not like is changing time for multiple services… they can add multiple, more flexible,
but not by doing some small gaps between; something more reasonable… friendly for both salon and clients, e.g. someone
is coming with sons".

## Context

A visit of several services (ADR 0095) is several appointments back to back, a person for each (ADR 0096). Since
2026-11-26 the client had to finish one service in full — who with **and a time** — before "Add another service"
worked, and the time was then thrown away because the visit had grown: time, add, time again, add, time again. With
the staff step (ADR 0104) between the list and the times, that is three screens for each added service and the time
is tapped once per service.

Other booking products let a client gather the services first and choose one time for all of them, and separately
offer bookings for more than one person (Fresha's group appointments, Booksy's Family & Friends), as their help
pages describe them (read 2026-12-08).

## Decision

**Stage 1 (this change).**
- **"Add another service" needs only "who with".** It works with or without a time. The client can gather the whole
  visit and tap a time once, at the end.
- **A time already tapped rides along** through the list and the staff step (`start` stays in the address). Back on
  the time page it is still chosen when the longer visit fits there, and Continue is ready.
- **When it does not fit, the page says so**: "16:30 is not free for everything you have chosen. Please choose
  another time." (`Booking.Public.TimeGone`, a `status` notice above the times). Nothing is chosen and Continue waits.
  This is only said for a visit of several services; one service with a stale time falls back quietly as before.
- **The parts of a visit stay back to back**, with no gap between them: one arrival, one stretch in the diary. The
  salon's diary gets no slivers from a visit, and the client is not asked to place each part.
- The "finish this service first" notice remains only for "who with" (`Booking.Public.Finish.Staff`); the two wordings
  that asked for a time are removed in both languages.
- This withdraws the first two points of ADR 0096's addendum of 2026-11-26.

**Stage 2 (planned, not built): coming with someone.** When adding a service the client says whether it is for them
or for someone with them ("my son"). A guest's service may run at the same time with another person, or straight
after with the same person; the same service may then appear twice in a visit (today each service once). One set of
contact details, one confirmation, one way to cancel; the appointment carries the guest's first name for the salon.
Needs an additive column and a salon setting; its own ADR and PR.

**Stage 3 (planned, not built): start times that suit the diary.** Offer the times that sit flush against the
appointments already in the day first, and do not offer a start that would leave a gap shorter than the salon's
shortest service. A salon setting, off by default; its own ADR and PR.

## Consequences

- Fewer taps for a visit of two services: service, who, add, service, who, time, details — the time once.
- A link with `start=` for a visit it does not fit now shows one sentence instead of silently dropping the time.
- No data change, no migration, no new setting. Rollback: revert the PR.
- The mobile app's API is not touched; its screens follow in their own lane.

## Alternatives considered

- **A time for each service, with gaps allowed** (shop between a cut and a colour): flexible, but it is what the owner
  disliked — small gaps in the salon's day and more questions for the client. Two separate bookings already do this.
- **Ask for every service first, then people, then the time, as one wizard**: a bigger rebuild of four screens for
  the same result; the address-carried basket already allows the order "services, then time".
- **Keep the tapped time even when the visit no longer fits and move it to the nearest free time**: the client would
  get a time they did not choose.