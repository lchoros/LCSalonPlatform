# 0173. A client asks for their money back after a cancellation

Status: Proposed - Tier 2 (payments), the owner approves by merging
Date: 2026-12-28

A client could cancel online, but nothing said what happens to the deposit, nobody at the salon was told that it still
held money, and the free period stopped at 7 days. The owner wants: in time, the whole deposit goes back; late, the
salon decides; how long before the visit decides which (their example is two weeks).

## Decision

- **The free period is up to 60 days**, typed in hours or days and kept in hours as before. Clients read whole days from
  72 hours up ("14 days"); 24 and 48 hours stay as they are.
- **Late or in time is written on the visit when it is cancelled** (`Appointment.CancelledLate`), by the policy of that
  moment and from the beginning of the whole visit when it has several services. It cannot be worked out later, because
  the salon may change its policy. The late fee uses it too. A visit cancelled before this has no answer and is judged
  by today's policy, as its fee was.
- **Everything else is derived** from the visit and the ledger: what is held is the deposit, parts and payment for the
  visit, less what went back. Not gift vouchers (never cash), products or fees.
- **One small table, `money_back_requests`**, holds what cannot be derived: when the client asked, the reason, and the
  salon's "keep" with its note. One row a visit, which also makes a double post one request.
- **The desk says who is cancelling.** The day list and the visit's card ask it in place of "are you sure": "The client
  asked to cancel" or "The salon is cancelling". One tap answers and cancels, nothing is chosen beforehand, and a post
  without an answer changes nothing. The client's phone call is judged as their own cancellation online. The salon's own
  is never late: all of it is due, and no late fee is proposed (this changes ADR 0022).
- **Older visits "cancelled by the salon"** may have been a client's call: nobody knows, so they are judged by the policy.
  In time is due; late is the salon's decision, with no promise, and on the list only once the client asks.
- **A client who phones after the visit began is late**, also at a salon without a free period.
- **Due**: cancelled in time, or cancelled by the salon, however late. **Asked for**: late, and the client asked.
  A late cancellation nobody asked about is not on the salon's list.
- **The salon's list "Money to give back"** leads to the pages that return a deposit (ADR 0156) or give money back
  (ADR 0168). There is no second way to move money, nothing is automatic and no gateway is called. The visit leaves the
  list when nothing is held.
- **"Keep the deposit"** only answers a late request that is still open. It takes the visit's lock, reads, then writes: if
  the money went back a moment before, it is refused. Money handed back after a "keep" can still be recorded, and then
  the visit reads as given back.
- **The client gets an email**, never a text, when money for a cancelled visit is recorded as given back or the salon
  keeps it. Both can be reworded under Messages.
- **Who**: `Payments.Record` with `Clients.View`, as for returning a deposit.
- **Privacy**: the client sees only their own visit (ADR 0154). Requests are in the client's copy, follow the visit in a
  merge, and are deleted when the client is erased. The form asks for nothing about health.

## Not decided here

- A visit booked inside a long free period is late from the start and cannot be changed online; the settings page says so.
- Asking online for money back after a finished visit: the client asks the salon, which uses ADR 0168.
- The phone app still says the period in hours.

## Consequences

- One additive migration: a nullable column and a table with the tenant filter and forced row-level security.
- Older cancelled visits that still hold money appear on the list as soon as this is live.

## Rollback

Revert the merge; the column and the table can stay unused. A salon that set more than 7 days keeps its number, which
the old settings page then refuses to save again until it is lowered.
