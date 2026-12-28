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
