# 0135. Booking into a service's gap (processing time)

Status: Decided — owner may veto (the database rule in step 2 is Tier 2 and waits for the owner)
Date: 2026-12-14
Issue: the owner, 2026-12-14: **"check if appointments include breaks, e.g. a service can take 3 hours but there could
be 1 hour gap so someone else can book"**, then **"when it comes to availability in the calendar user should be able to
book in that gap yes?"**, with screenshots of the salon's old system.

## Context

The pilot salon's old system already does this. In its diary, one stylist does two "Foils Highlights" visits woven
together: Michal 11:00–12:00 (1/2) and 13:00–14:00 (2/2), Roksana 12:00–13:00 (1/2) inside Michal's gap and
14:00–15:30 (2/2). Two three-hour colours take four and a half hours. Its "Time gaps" dialog on a service has prep time,
gap time (the gap's length and the length of the first part) and recovery time.

What we have on `main` (b4610e6):

- **The service knows its gap.** `Service.ProcessingMinutes` (0–240) and `Service.ProcessingStartsAfterMinutes`
  (ADR 0013), set on the service forms, checked by `ServiceRules.ProcessingFitsInside`, filled in by the service import
  and the demo salon. They are the old system's "gap time" and "1st part of the service".
- **Nothing that books reads it.** `AvailabilityCalculator` treats a visit as one solid block from `Start` to
  `End` + buffer. `BookingService.BookAsync` and `MoveAsync` check against that block. The database rule from the
  `Appointments` migration, `EXCLUDE USING gist (staff_member_id WITH =, tstzrange(start_at, end_at, '[)') WITH &&)`,
  refuses any overlap for the same person even if a screen offered one. ADR 0012 left this out on purpose ("the engine
  gains split busy intervals without changing the constraint"). ADR 0067 refuses diary-file rows that fall in a gap.
- **Two smaller things found on the way.** `Service.BufferAfterMinutes` (the old system's "recovery time") is documented
  as blocking time after the service, but availability only uses the salon-wide `BookingSettings.BufferAfterMinutes`.
  There is no "prep time" on a service. Neither is part of this decision; both are follow-ups below.

So the plan's tick on "processing time" covers the service settings only. Without this, a salon that moves to us loses
bookings it makes today.

## Decision

### The rule

A visit has a **client time** and a **staff time**.

- **Client time** is the whole visit, `Start` to `End`. Reminders, emails, the client's own pages and the app show this.
- **Staff time** is the visit's **active parts**: `[Start, GapStart)` and `[GapEnd, End)`, then the buffer after
  `End`. During the gap the staff member is free, and anything whose own active parts fit around the other active parts
  can be booked there: a short service that fits wholly inside, or another colour woven in as in the screenshot.
- A visit without a gap has one active part, `[Start, End)`, so everything booked today behaves exactly as before.

### What a visit keeps

Two nullable columns on `appointments`, `gap_start_at` and `gap_end_at` (`Instant?` on `Appointment`), written when
the visit is booked from the service's `ProcessingStartsAfterMinutes` and `ProcessingMinutes`. The visit keeps its own
copy, so changing the service later does not reshape visits already in the diary. If the person's own duration
(ADR 0018) is too short to hold the service's gap, the visit gets no gap: one solid block, failing closed.

Moving a visit (diary drag, reschedule) moves the gap with it. Staff can stretch or shorten the gap on one visit (a
colour needs longer to develop); the second part moves later or earlier and `End` with it, checked like a move.

### The database rule

The rule stays in the database, so a double booking stays impossible whatever code path writes. Its range becomes the
active parts, as a multirange, with no new table:

```sql
EXCLUDE USING gist (
  staff_member_id WITH =,
  tstzmultirange(
    tstzrange(start_at, coalesce(gap_start_at, end_at), '[)'),
    tstzrange(coalesce(gap_end_at, end_at), end_at, '[)')) WITH &&)
```

Without a gap the second range is empty and the first is `[start_at, end_at)`, so the rule is the same as today for
every existing row. Multirange GiST support is PostgreSQL 14+; local and CI run 17, and the hosted pilot database's
version is checked before step 2 is published.

The new rule only ever allows more than the old one, so every existing row already obeys it. The migration adds the
columns, adds the new rule, then drops the old one, in one migration. **Rollback:** put the old rule back. That only
succeeds while no visit sits inside another's gap, so the rollback note says to cancel or move those first; the query
that finds them goes in the PR.

A considered alternative was an `appointment_busy_parts` table holding the rule, one row per part. It needs a write per
part on every booking, move and cancel, and a backfill. The multirange keeps one row per visit and one rule. Rejected.

### Availability

- `StaffAvailabilityInput.Busy` carries the active parts of each booked visit (and of a kept waitlist time), not the
  whole visit.
- A candidate start is tested part by part: each of the new visit's active parts against the staff member's busy parts,
  never the whole block. The new visit's own shape (first part, gap, second part) comes from the service and the
  person's duration. `IsFree`, `TidyStarts` (ADR 0111) and the visit plan for several services (ADR 0095) use the same
  test. A visit with several services still runs its services one after another.
- The calculator stays pure, so FsCheck property tests cover it: no two active parts of one person ever overlap, and
  with no gaps anywhere the slots are exactly today's.

### Who may book into a gap

- **The desk and the diary: always.** Reception can see the gap and drop a booking into it.
- **Online (website and app): a salon setting, `BookingSettings.OnlineBookingInGaps`, off by default.** Most salons
  only let reception fill gaps, because the stylist judges whether the second client really fits. When it is off, the
  online calculator treats a gap as busy, exactly as today. The owner asked whether clients should be able to book there
  ("user should be able to book in that gap yes?"); turning it on for the pilot salon is one switch in Booking settings
  if the old system lets clients do it. **Owner may veto the default.**

### The diary

A visit with a gap shows as two blocks, "1/2" and "2/2", with a lighter, hatched band between them marking the gap.
The band is free space: another visit lays out in the same column, and clicking it opens a new booking at that time,
as clicking any free time does. Dragging either block moves the whole visit with its gap. The card shows the gap's
times and, for staff, stretch or shorten.

### The client and the room

- **The client** is in the chair for the whole visit. A client cannot book themselves online into a time that overlaps
  another of their own active visits. At the desk this is a warning, not a refusal: a nail service for the same client
  while the colour develops, with another staff member, is normal salon work.
- **Chairs, basins and rooms** are not modelled. A salon with fewer basins than stylists still has to watch that by eye.
  That is the "resources" item already in v1.1.

### What does not change

The client's emails, reminders, booking pages and app show the whole visit. Prices, deposits and the ledger are per
visit, as now. The staff calendar feed (ICS) keeps one event per visit with the gap in its description.

## Steps (one small PR each, merged before the next)

1. **This ADR and the PLAN line.** Tier 0.
2. **The visit keeps its gap, and the database rule.** Migration (columns, new rule, old rule dropped), `Appointment`
   gap fields, `BookingService` writes them on booking and keeps them on a move, the import writes them. Integration
   tests that fail first: two woven colours are accepted by the database, a visit over an active part is refused, a visit
   with no gap is refused exactly as before. Nothing new is offered on screen yet. **Tier 2, `needs-owner`** (an altering
   migration on the double-booking rule).
3. **Availability by active parts.** Calculator, `AvailabilityService`, `IsFree`, `TidyStarts`, the visit plan;
   `OnlineBookingInGaps` (off) in Booking settings, both languages; FsCheck properties. Tier 1.
4. **The diary.** 1/2 and 2/2 blocks, the gap band, clicking into the gap, dragging the visit whole; mobile screenshot.
   Tier 1.
5. **Stretch or shorten a gap on one visit**, from the card. Tier 1.
6. **The client's own overlap** (refused online, a warning at the desk) **and diary-file rows in a gap** (ADR 0067's
   refusal lifted when the row fits the service's gap). Tier 1.

## Step 4 as built (2026-12-23)

- The calendar lays out a visit's active parts, not the whole visit, with `AppointmentGapRules.StaffTime` (the
  engine's own rule, without the buffer, which the diary has never drawn). So a visit booked into the gap, or two
  colours woven together, sit one above the other at full width; only real overlaps of active parts take side lanes.
- The two parts say "1/2" and "2/2". A gap at the very start or end of a visit leaves one active part, which has no
  label. Every part's tooltip carries the whole visit, which part it is and the processing time.
- The gap is a hatched band under the visits, "Processing 11:00–12:00". The calendar never had "click a free time to
  book", so the band itself is the way in: it opens the desk's booking form for that person and day, where the gap's
  times are offered because the desk may always book a gap. A time preset on that form is not built.
- Dragging either part proposes a new start for the whole visit: each part carries the visit's first row and length
  (`data-visit-row`, `data-visit-span`), the outline is the whole visit, and both parts and the band travel together.
  The band is marked non-draggable, or the browser starts its own link-drag when it slides under the pointer. The server
  still decides, through `MoveAsync` with the desk's audience, as before.
- The phone's list and the visit card name the visit once, whole, with a "Processing" line; the card adds "{person} is
  free for another client in this time."
- Not in step 4: the day list, My day and the dashboard's occupancy (next), stretching a gap (step 5).

## Step 5 as built (2026-12-23)

- The visit's card has a "Processing time" choice (5 to 240 minutes, in steps of 5, the current length chosen) and a
  Change button, only while the visit is active and has a gap. `IBookingService.ChangeGapAsync` keeps the gap's start,
  moves the gap's end, and moves the second part and `End` with it; `DurationMinutes` follows, and the price stays as
  booked.
- It is checked like a move, as the desk: `IAvailabilityService.CanHoldAsync` tests the visit's own new shape against
  everything the person is busy with (the visit itself left out) and their working hours that day, with no notice or
  step rule, because the visit is often already under way. The database's rule still has the last word.
- A history row like a move's, with the reason `GapChanged`, reads "Processing time changed" on the card. No event is
  published: the client's visit changes by minutes while they are in the chair, and nobody is texted.
- Found on the way and fixed here: a move was checked against the service's standard length only. Once a gap can be
  stretched, that would let a longer visit be moved to where its extra minutes run past closing. `MoveAsync` now also
  checks the visit's own length and gap with `CanHoldAsync`.

## Follow-ups (not in this ADR)

- Use the service's own `BufferAfterMinutes` (recovery time) in availability, as its comment already promises; today
  only the salon-wide buffer counts. A bug fix with its own test.
- Prep time before a service, as in the old system's dialog. Additive, when a salon asks.
- Chairs, basins and rooms: v1.1 "resources".

## Consequences

- Two colours woven together fit, as they do in the old system, and a short service fits in a gap.
- The double-booking guarantee stays in the database, now on the active parts.
- Every busy-time reader works with parts instead of one interval. With no gaps the results are unchanged, which the
  property tests hold.
- One more salon setting to explain; off by default, so nothing changes online until a salon chooses it.
