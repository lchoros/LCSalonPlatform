# 0158 — Merged cards are one person: erasure and the waitlist follow the chain

Status: Proposed — Tier 2 (GDPR), the owner approves by merging
Date: 2026-12-28

## Context
Two gaps between ADR 0017 (merge) and what came after it. Erasing a client (ADR 0062) cleared the cards merged
directly into theirs, but not a card merged into one of those, whose name stayed. And a merge moved visits, money,
consultations and links, but not waitlist requests (ADR 0041): the desk's list showed a dead card without a number,
and no text could reach it.

## Decision
- **The chain is walked, not flattened.** Erasure and the copy follow `merged_into_client_id` back from the kept card
  through any number of merges, inside the salon, and never follow a card twice. Pointers are not rewritten at a merge:
  who was merged into whom stays as it happened, and merges made before this change are covered without a migration.
- **Waitlist requests move with a merge**, open and closed. A request that an earlier merge left on a merged card is in
  the copy and goes with the erasure.
- **Both cards waiting for the same service become one open wish**, because a client waits once for a service. The
  entry that asked first stays open and keeps its place. The other is closed with a new outcome, `Merged`, and keeps
  what it asked for.
- **The open wish asks for everything either did**: from the earlier first day to the later last day, open where either
  was open, and both remarks (cut to 200 characters; the closed entry keeps its own in full). When the two do not name
  the same person, anybody will do. Offering a time they then refuse costs a text; not offering it costs the visit.
- **Except a wish whose last day has passed**: it gives its place but not its days, person or remark, as when a client
  asks again on one card.
- **A time kept for the closed wish (ADR 0065) stays kept**, now for the open one. When both hold a time, the open
  wish keeps its own and the clock passes the other on: one client holds one time.
- **Told on either card counts as told**, so the merge does not cause a second text within a day.
- **A booking closes the wish on the card that has the visit now**, since its event can arrive after a merge.

## Consequences
- No migration: `Merged = 3` is a new value in an existing number column.
- Cards that an erasure before this change missed keep their name, and requests on cards merged before it stay on the
  desk's list under the old card. Neither is repaired here; that needs a one-off data change.

## Rollback
Revert the PR. Moved requests stay on the kept card, which the old code reads; it shows no outcome, so `Merged` is
harmless.
