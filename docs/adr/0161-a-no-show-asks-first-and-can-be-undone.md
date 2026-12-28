# 0161. A no-show asks first and can be undone the same day

Status: Decided — owner's request (2026-12-28)
Tier: 2 (undoing can write a line on the client's account)
Date: 2026-12-28
Changes: ADR 0092 and ADR 0123 (a no-show was one tap); ADR 0012 (a no-show was final).

## Context

"No-show" and "Did not come" acted on the first tap and could not be taken back. A slip of the finger, or a client who
walks in twenty minutes late, left a wrong no-show on the client's card and in the reports.

## Decision

**It asks first**, in the way ADR 0123 fixed (`<details class="confirm">`, no script), in all three places that mark one:
the day list, the visit's card, and "Visits without an outcome". "My day" is read only and marks nothing. The question
says what follows for that visit: its time becomes free, the deposit held stays with the salon unless returned, the next
page offers the fee (the amount left after the deposit), the client is not told, and it can be undone today.

**It can be undone until the day it was marked is over**, in the salon's zone. The day of marking counts, not the day of
the visit, so a forgotten visit of last week marked today can be put right today. The day list shows today's marked
no-shows with "Undo no-show"; so does the card. The fee page and the forgotten-visits list lead to the card.

- `AppointmentStateMachine.UndoNoShow` is the one way out of a no-show. It takes the history row that marked it and
  returns the visit to that row's earlier status. The table of allowed moves is unchanged: a no-show stays terminal
  for every other caller.
- The history gets a row, "No-show undone", with who did it. The first row stays.
- Permissions are those of marking: `Bookings.Manage` and `Clients.View`. Every role that has both also has
  `Payments.Record`, so nobody waives a fee through this who could not waive it on the fee page.

## What a no-show set off, and what undoing does

| Case | Undo |
|---|---|
| No fee added | Nothing to do. A fee is only ever added by a person (ADR 0022). |
| Fee added, not paid | A `FeeWaived` line is added with the note "The no-show was undone.". The fee's line stays. |
| Fee already waived | Allowed, no new line. |
| Fee paid | **Refused.** No kind of line gives a fee back, and what to do with the money is a person's decision. |
| Deposit held | Untouched. Keeping it never wrote a line (ADR 0023); it counts toward the bill again. |
| Deposit returned since | Allowed, untouched. The visit has no deposit, and a second cannot be recorded (ADR 0123). |
| Message | None is sent for a no-show, and none for undoing it. |
| Reminders | They read the status, so a visit still to come gets the ones that are due. Each goes once for a time, so none is repeated. |
| The time booked by somebody else | **Refused**, on the exclusion constraint of ADR 0012, with a message. |
| The time kept for a waiting client | **Refused** until it is let go: that client has been told it is theirs. |
| The client booked elsewhere at that time | Allowed and said, like any booking the desk makes (ADR 0135). |
| The client's details erased since | **Refused.** |
| New-client limit (ADR 0149) | Not checked: the desk is never restricted. The visit counts as active again. |
| Reports, dashboard, client card | They read the status, so they are right at once. A daily summary already emailed is not sent again. |

The waiver, the status, the history row and the event `AppointmentNoShowUndone` are one transaction: all or nothing.
Undoing holds the visit's row, and adding a fee now takes the same lock, so a fee cannot land on a visit that is no longer
a no-show.

## Consequences

- One more tap for each no-show.
- **After a fee was waived by an undo, that visit can carry no other fee**: the database allows one per visit. The
  question says so. Allowing a second needs a change of index, and was not worth it for this.
- A paid fee taken by mistake is still put right by hand, outside the app.
- A visit of several services is marked and undone one service at a time, as before.

## Rollback

Revert the PR. No migration. Visits already undone keep their history rows; the old code reads such a row as "Booked" or
"Confirmed".
