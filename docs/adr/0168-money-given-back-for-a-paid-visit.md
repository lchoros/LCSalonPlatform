# 0168. Money given back for a paid visit

Status: Proposed - Tier 2 (payments), the owner approves by merging
Date: 2026-12-28

A client who is unhappy with a paid visit gets some or all of the money back. The salon could give it back but not
record it (ADR 0061, 0064, 0156), so the drawer was short and the reports too high. Two sums were stranded: a part paid
for a visit that was then cancelled, and an online deposit that made the total more than the price (ADR 0165).

## Decision

- **Its own kind of line, `VisitRefund` (16)**: money out, with a method, who, when and a reason that must be given.
  Never edited; several per visit. It records only: the salon hands the money back itself. It goes through
  `IPaymentProvider.RecordRefundAsync`, as a product return does.
- **At most the money the salon took for the visit itself**: the payment, the parts and a deposit that paid for it, less
  what went back before. A deposit that can still be returned keeps its own way (ADR 0156) and is not offered twice.
  Not a gift voucher used on the visit, not products (ADR 0040), not fees.
- **Only when the visit is settled, or did not take place** (cancelled, no-show). A visit still being paid is refused.
- **The bill stays paid.** A refund never counts against what is left to pay, so nothing shows the client as owing it.
  This is safe only because an unsettled visit cannot be refunded. For the same reason a no-show whose money went back
  cannot be undone: the visit would come back with that money counted as paid.
- **The visit's lock first, then read, then write.** The form carries the id of its line: sent twice, it is one refund.
- **It counts on the day it is given back**, for a visit of any day. A wrong method is put right as on other lines.
- **Receipt**: what went back, when and how, and what was paid in the end. The reason is not on it.
- **Staff commission does not change.** The work was done, and a share taken back later would change a month already
  paid out. The value of completed visits and the top services stay at the booked price too.
- **The reason is a note on a line of money**, so it follows ADR 0062: in the client's copy, moved by a merge, and kept
  when the client is erased, as a waiver's reason is. The form asks for nothing about health.
- **Who**: `Payments.Record` with `Clients.View`, as for a product or a deposit going back.
- **Where**: on the bill, behind a disclosure. The visit's card, its fee page and the client's card lead there from a
  cancelled visit that still holds money.

## Not decided here

- Taking a refund back that was recorded by mistake, or with a wrong amount.
- A part taken by mistake on a visit still being paid, and a completed visit paid only in part.
- Lowering commission after a refund. A refund of a fee. Putting value back on a gift voucher.
- A refund through a payment gateway: money charged online is given back in the gateway's own pages.

## Consequences

- No migration: a kind is a number, and no check constraint names the kinds a visit's line may have.
- "Left to pay" is no longer shown on the bill of a visit that did not take place.

## Rollback

Before the first refund: revert the merge. After it: take out the form and its route only. The old code would leave the
lines out of the till and the reports, which would then be too high.
