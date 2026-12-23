# 0146. Booking into a gap from the diary: the form knows which gap

Status: Decided — owner may veto (2026-12-23), Tier 1 (a new behaviour on an existing desk screen, no migration)
Date: 2026-12-23
Issue: ADR 0135 left "a time preset on the desk form when coming from the gap band" unbuilt; the owner's reason for
the whole feature (2026-12-14) is that the desk books other clients into a colour's processing time.

## Context

- The diary draws a visit's processing gap as a striped band (ADR 0135, step 4). The band was a link to the desk's
  booking form for that person and day, and nothing more. On the form the desk had to find the gap's start again in a
  list of every free time that day: 36 buttons on a 09:00–18:00 day.
- The form keeps its state in the query string through three GET forms and several links, and the time buttons are
  small POST forms (ADR 0012).

## Decision

1. **The band names its visit:** `/admin/appointments/new?date=…&staffId=…&gap=<visit id>`, built by
   `CalendarController.GapBookingPath`.
2. **The form looks the visit up again**, through the tenant filter, every time it renders. It shows the line only when
   all of these hold:
   - the visit is live (booked, confirmed or arrived) and has a gap;
   - its gap is on the chosen day;
   - its person is the chosen person.

   It never trusts times from the address, so a visit that moved, was cancelled or belongs to another salon shows
   nothing.
3. **What the desk sees**, above the times:
   - "Booking into Olivia's processing time with Anna, 11:00–12:00 (60 min). Times that start inside it are marked."
   - Every offered time that starts inside the gap (start included, end not) with that person wears the band's stripes
     and "In the gap".
   - Once a service is chosen and none of its times starts inside the gap, the second sentence becomes "Nothing for
     this service fits inside it; a shorter one may." Which times fit stays the availability engine's call (desk rule,
     ADR 0135); the form only marks them.
4. **The gap travels with the form:** the client search, the choices form, every time button and the
   "next free day" link carry `gap`. A refused time (taken meanwhile) re-renders with the line.
5. **No line under "anyone".** There each start goes to the least busy person (`AvailabilityCalculator.ForAnyStaff`),
   not to the gap's person, so marking would be wrong. The gap still travels, so choosing the person again brings the
   line back.

## Consequences

- One more cheap query on the form when `gap` is present: a single visit by id, joined to its client's first name.
- No new setting, table or permission. The form's other paths are unchanged when `gap` is absent.
- Not done: a list of only the gap's times. The whole day stays on the page, so the desk can still choose otherwise.
