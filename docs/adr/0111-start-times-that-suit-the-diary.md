# 0111. Start times that suit the diary

Status: Decided — owner may veto
Date: 2026-12-08
Issue: the owner (2026-12-08) — clients booking online should not leave "small gaps" in the salon's day. Stage 3 of
ADR 0107. Starts are offered on a fixed grid (`BookingSettings.SlotStepMinutes`, 15 by default, ADR 0012), so a
client can pick 10:15 when the visit before ends at 10:00 and leave a quarter of an hour nobody can book; and when
the desk lengthens a visit to 10:20, the next start on offer is 10:30.

## Decision

- **A salon setting, off by default**: `BookingSettings.TidyStartTimes`, a tick on a new settings tab "Start times"
  (`Features/Settings/StartTimes`, `admin/settings/start-times`, owner only, `Settings.Manage`), with one sentence:
  "Clients are offered the time straight after another appointment, and no time that would leave a gap shorter than
  your shortest service." Typed settings are key/value rows: no migration.
- **When it is on, for clients**, a start is offered only when it leaves that person **no sliver**: no free stretch
  longer than zero and shorter than the salon's **shortest active service** (base durations; services switched off do
  not count; a person's own length for a service does not change the measure), before the start or after its end. The
  new visit's own buffer counts as part of it. A free stretch runs to the neighbouring busy block (a visit with its
  buffer, time off, a time held for the waitlist) or to the edge of the person's working range.
- **Flush starts are offered, also off the grid**: the end of each busy block of a person and the start of each of
  their working ranges, when the service fits from there and the notice and the booking horizon allow it. A visit
  lengthened to 10:20 gives a 10:20 on the page. No duplicates; ordered by time.
- **Never an empty day by this rule alone**: when the rule would take every start of a day that the plain grid has
  times on, that day shows the plain grid, unchanged. A day with nothing on the grid can still gain a flush start
  (an hour 09:05–09:40 for a 30-minute service).
- **"Anyone available"**: the rule is applied to each person first, then the engine's usual choice (the quietest day,
  then the salon's order) picks one person per start from what is left. A start that is a sliver for Anna and flush
  for Tom goes to Tom. The empty-day fallback is judged on what the page would show (the union), not per person.
- **A visit of several services** (ADR 0095, ADR 0096) is judged **one stretch per person**: with one person for
  every part, the whole visit (sum of the parts, then the buffer) is one block. With different people, each person's
  own parts (each with its buffer) are their blocks, and a gap between two of one person's blocks inside the same
  visit counts like any other gap. The planner already searches assignments depth first; an assignment that leaves
  anybody a sliver is passed over for the next one, so a start is offered when some assignment suits everyone. The
  first part's people's flush starts join the grid as candidate starts. This is the full rule, not the "first start
  and last end only" shortcut.
- **When it is off, nothing changes**: every caller gets the grid it gets today, byte for byte (an integration test
  compares the time page, every rule and five kinds of visit with the plain answer).
- **The pure rule** lives in `Salon.Services/Availability/TidyStarts.cs` beside `AvailabilityCalculator`: no EF, no
  clock. `AvailabilityCalculator.ForAnyStaff` was split so its choice of one person per start (`OnePerStart`) can be
  reused; its output is unchanged. Example tests and FsCheck properties cover it.

### Who follows the rule (`SlotRule`)

`IAvailabilityService` gained an overload of `GetSlotsAsync` and of `GetVisitPlanAsync` that take a `SlotRule`; the
old overloads are `SlotRule.Grid`.

| Caller | Rule | Why |
| --- | --- | --- |
| Public time page and `POST /api/v1/booking/availability` (`ChooseSlotHandler`, both its calls) | `Client` | where clients are offered starts; the app's API asks the page's own query |
| Client's "change the time" page (`RescheduleHandlers`) | `Client` | reschedule by the client follows the public rule |
| Booking check (`BookingService.BookVisitAsync`), move check (`BookingService.MoveAsync`), "anyone" settled at booking and at a client's change (`PublicBookingService`), waitlist "is the freed time bookable" (`WaitlistOfferService`) | `Bookable` | a start the client may have been offered **or** a grid start is accepted, so a flush start off the grid can be booked and moved to, and the desk's own times still book |
| Desk booking form (`BookForClient`), diary card's move times (`AppointmentCard`), demo seeder | `Grid` (unchanged calls) | the desk is never restricted; it may leave a gap on purpose |

- **The rule shapes what is offered; it is not enforced at booking.** A start offered a minute ago can become a sliver
  start because somebody else booked next to it; refusing it then would send a client away from a time that is
  free. A crafted post of a grid start that the rule hides is booked like a desk booking would be. With the setting
  on, `Bookable` accepts the union of the client's starts and the grid's.
- A freed time offered to the waitlist (ADR 0056, 0065) is the place of the visit that left; it is checked as
  `Bookable`, so a freed time that began off the grid (straight after another visit) can be offered too.

## Consequences

- With the setting on, a client sees fewer quarter-hour starts next to visits and sees the time straight after a
  lengthened visit. The salon's day fills without holes nobody can book.
- A salon whose shortest service is very short (a 5-minute fringe trim) sees almost no change: the measure is the
  salon's own.
- The availability service does a little more work when the setting is on (the grid and the tidy answer, one query
  for the shortest service). Nothing changes when it is off.
- Rollback: untick the setting; or revert the PR. No data change.
- The mobile app (ADR 0097) gets the same times from the API when the setting is on; it needs no change.

## Alternatives considered

- **A smaller grid (5 minutes)**: more starts, more slivers, a longer list to scroll on a phone; it hides nothing.
- **Only flush starts** (Booksy's "fill the gaps" style): the tidiest diary, but an empty day would offer one time
  per person, and a client who wants 14:00 on a quiet day could not have it. Hiding only slivers keeps the choice.
- **Ranking instead of hiding** (flush starts first, slivers last): keeps every time on offer, so the gaps still
  happen; and a ranked list of times reads as out of order on the page.
- **End-flush starts too** (the start that ends exactly where the next visit begins, off the grid): not built. The
  owner asked for starts that sit after a visit; the grid start before a visit is usually flush already. Can be added
  to `TidyStarts.FlushStarts` later.
- **Enforcing the rule at booking**: see above; it would refuse free times for a reason the client cannot see.

## Owner may veto

- The new tab "Start times" (there was no booking-rules page to put the tick on).
- The measure is the shortest **active** service's base length, whoever offers it.
- Not enforced at booking; `Bookable` accepts grid starts the rule hides.
- The waitlist check uses `Bookable`.
- The fallback day shows the plain grid (slivers included) rather than nothing.