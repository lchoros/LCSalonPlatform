# 0156. A deposit and a gift voucher count once

Status: Proposed — Tier 2 (payments), the owner approves by merging
Date: 2026-12-28

Two ways to get a visit's money wrong. A deposit could still be returned after it had come off a paid bill, so the visit
stayed "paid" with less than its price. A gift voucher used while another till took a payment did not see it, so the two
together came to more than the visit cost.

## Decision

- **A deposit that paid for the visit does not go back.** It is used when the bill is settled and needed it: the final
  payment is on the bill, or the visit is completed and nothing was left to pay (the deposit covered it, alone or with
  parts and vouchers). The request is refused and the page says why instead of offering the return.
- **Otherwise it still goes back**: before the visit, after a cancellation or a no-show, and from a bill with something
  left to pay, which then has that much more to pay. So does a deposit the bill did not need, such as one the gateway
  reported after the visit was paid in full.
- **A used deposit does not block erasing a client** (ADR 0062). It is no longer the client's money, and since it cannot
  be returned, asking for that first would mean the client could never be erased.
- **One lock, taken first.** Paying a bill or a part of it already held the visit's row (ADR 0061). Using a voucher and
  returning a deposit now do the same. The order is always the visit, then a voucher or a product. No path may take a
  visit's lock while it holds a voucher's.

## Consequences

- No migration. Returns already recorded against paid bills stay as they are; the ledger is not rewritten.
- A salon that wants to give a client money back after a paid visit has no line for it, as before (ADR 0061).

## Rollback

Revert the merge. No data changes shape.
