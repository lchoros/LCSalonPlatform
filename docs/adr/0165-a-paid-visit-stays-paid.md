# 0165. A paid visit stays paid

Status: Proposed - Tier 2 (payments), the owner approves by merging
Date: 2026-12-28

Changing a visit's status read it without a lock. A cancellation or a no-show that had read "arrived" or "confirmed"
waited for the checkout to finish and then wrote over "completed": the money was taken and the visit said cancelled. The
other way round, a cancelled visit could become completed, and one could be moved after it was cancelled.

## Decision

- **Every change of a visit's status or time takes the visit's lock first** (ADR 0156), then reads it: confirm, arrived,
  complete, no-show and its undo, cancel, move, the length of its gap, and recording a missing outcome. The state
  machine judges the visit as it is, also when the same request had read it earlier.
- **Whoever comes second is told, in the words already there**: the day list says the status does not allow it, the card
  that the visit cannot be moved, the client's link that the visit is no longer on.
- **The lock lasts as long as the transaction.** The booking service opens its own when the caller has none, so no caller
  can forget it. In practice only the demo seeder calls without one.
- **The visit first, then anything else.** A client's link that cancels a visit of several services locks all its parts
  first, in the order of their ids, so two links to one visit cannot wait for each other.
- **A deposit taken at the desk is at most what is left to pay for the visit** after its payments, parts and gift
  vouchers. The amount the page proposes is capped the same way, and with nothing left the deposit is refused. Products
  do not change the limit: they are paid apart from the visit's price (ADR 0037).
- **A deposit the gateway has already charged is still recorded in full** when it is the amount the booking asked for,
  whatever is left. The salon holds that money, so it must be on the ledger to be given back. A deposit the bill needed
  even in part counts as used once the bill is settled, and then does not go back (ADR 0156).

## Consequences

- No migration. Visits already written over, and deposits already above what was left, stay as they are.
- Two people changing one visit wait for each other for the length of one request.

## Rollback

Revert the merge. No data changes shape.
