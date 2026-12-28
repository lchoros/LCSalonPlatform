# 0170. The deposit said before booking is the one asked for

Status: Proposed. Tier 2 (a right code can now sign a client in without booking), the owner approves by merging
Date: 2026-12-28
Refines ADR 0023 (the client's own percentage).

The details page said the deposit without the client's own percentage, and the booking used it. A client set to 100% read
"£6", or nothing, and learned after booking that it was the full price. One set to 0% was told of a deposit nobody
would ask for. The page of a time kept for a waiting client (ADR 0065) said no deposit at all.

## Decision

- **One place for the rule**: `IDepositTermsService`. The booking, the details page and the kept time ask it.
- **Signed in: their own amount**, for every service of the visit.
- **Not signed in: what anybody is asked for.** The page never looks up what was typed, or whoever types a number would
  learn how the salon treats that client. No extra sentence is shown to everybody.
- **The code shows a higher deposit: nothing is booked yet.** The client is signed in and returns to the last step, which
  now shows their amount and one button. No second code, no new page, and nobody else has an extra step. An address
  proven before the form (ADR 0153) works the same way.
- **A lower deposit, or none: booked at once.** Nobody minds paying less, and the confirmation says it.
- **Where the client cannot be signed in** (`Features:ClientPortal` off) a higher deposit is booked too, and the
  confirmation says the amount is not the one shown before.
- After such a change the card payment page (ADR 0082) does not open by itself: the confirmation comes first, with its
  "Pay" button. What is charged is unchanged: the amount booked.
- **The kept time says its deposit** before the tap that books it. The link went to the client's own number. If nobody has
  proven that number (ADR 0155), the page shows the usual amount and, once booked, the real one.

## Consequences

- While the client reads the higher amount the time is not held, as on the details page before. If it goes, they are told.
- The code is spent by then. The same code posted twice answers "that time has been taken", as for any spent code.
- With codes switched off by the salon nobody proves anything. The confirmation shows the booked deposit, as before, without
  a remark. So there, somebody who books with another person's number can still see that person's deposit.
- **The phone app is unchanged.** Its API does not know the client before the code and says no deposit at all, before or
  after booking. A client with any deposit does not learn of it in the app. That needs a screen, so it is a separate change.

## Rollback

Revert the merge. No data and no setting changes.