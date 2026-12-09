# 0126. Counts on the admin tiles, and letting a kept time go from the calendar

Status: Decided — owner may veto
Date: 2026-12-09
Issue: orchestrator's lane `agent/m3-125-admin-tile-counts`. ADR 0116 listed "counts on admin tiles" as not built;
`docs/PLAN.md` listed "letting it go from the calendar itself" (ADR 0069) as not built.

## Context

ADR 0114 gave the tiles of `/book` a count that follows the search, and ADR 0116 made the admin searches live, but the
admin tiles still said nothing, and two of them carried a count of their own in the label ("Low stock (2)", "Can be used
(1)") that ignored the search. The shared `_FilterTiles` partial is used by four lists: `/book` (already counted), the
admin services, products and vouchers. Every one of the three admin lists is a filter over rows, so all three get counts.

A time kept for a waiting client (ADR 0065) shows on the calendar as a block (ADR 0069) that only led to the day list,
where the button to let it go is. A visit's block opens its own card page in the calendar slice.

## Decision

- **Counts on every admin tile, under the search, whichever tile is chosen.** Services ("All" and each top-level
  category, its subcategories' services included), products ("All" in use, "Low stock", "No longer used") and vouchers
  ("Can be used", "All"). Each count is what the tile would list with the search typed now: the same unit as the list's
  pager (a service row is a service, each variant a card of its own, so the pure `CatalogueCounts.CountServices` counts
  services where `/book` counts entries).
- **Counted over the rows the handler already reads, with the list's own rules; no extra query.** All three lists read
  their rows once and filter in memory (ADR 0032, 0036, 0057), with rules SQL would have to copy: the word search over
  four fields, `StockRules.IsLow`, and a voucher's status from its balance, expiry date in the salon's zone and refund.
  A grouped SQL count would be a second query that can disagree with the list it labels. Counting the rows in hand is
  one pass, no query per tile, through the tenant filter like the list (tested: another salon's rows are not counted).
  If a list ever pages in the database, its counts move there with it.
- **Under a typed code the voucher list shows every voucher it finds** (ADR 0057, unchanged), so both voucher tiles
  count the same rows then. The count is honest about what a tap would show.
- **The labels lose their own counts**: "Low stock", "No longer used", "Can be used"; the badge carries the number.
  The "No longer used" tile is still offered only while the salon has such products, whatever the search, so the row
  does not jump while the desk types.
- **The look and the words are ADR 0114's, reused.** The badge is drawn from `data-count`; a tile with nothing is pale
  and still a link; no new style. The accessible name says it ("Hair, 2 services"), with admin keys because `/book`'s
  are worded for clients: `Catalog.List.TileCount`, `Products.List.TileCount`, `Payments.Vouchers.TileCount` (`.One`
  and `.Many`, both languages; Polish "Włosy, usługi: 2" as on `/book`).
- **Live search keeps them current**: `swap-part.js` patches every part of `<main>` that changed, tiles included, so
  the counts follow as the desk types. No script change.
- **A kept time opens its own card** at `/admin/appointments/calendar/kept/{offerId}?view=&date=&staff=`, in the
  calendar slice, as a visit's block opens its card. On a phone the block can be one row high and a week column a few
  centimetres wide; a page of its own gives the question the whole width, with no overlap and no sideways scroll. The
  card says for whom, what, with whom and until when, links to the day list, and asks before it lets go, with the
  no-script confirm of cancelling a visit (ADR 0092): `<details class="confirm">`, the button as `<summary>`, the
  question and a red "Yes, let it go" in `confirm-panel`.
- **The release goes through the calendar slice**: `POST .../kept/{offerId}/release` sends `ReleaseKeptTimeCommand`,
  whose handler calls `IWaitlistOfferService.ReleaseAsync`, as the ReleaseHeldTime slice does; no slice references
  another. Same permissions as the calendar (Bookings.Manage and Clients.View, which are also the release's),
  antiforgery, and back to the same view: day or week, day, person. Only a parsed day and person are put in the
  address. Another salon's offer, one let go and one whose minutes ran out are a 404, card and post alike. The card
  reads the offer with a new `IWaitlistOfferService.FindKeptAsync`, the same "kept" rule as `KeptBetweenAsync`.
- **Words**: the question and the "Yes" are the day list's and the waitlist's own (ADR 0123,
  `Appointments.Waitlist.Held.ReleaseSure`, `.ReleaseYes`), so the three places cannot drift apart. The card had its
  own copies while PR #183 was open; they were removed when main, with #183 in it, was merged into this branch.

## Consequences

- No migration, no new dependency, no new script or style. New strings in en-GB and pl-PL.
- Existing assertions changed on purpose: the product and voucher tiles' labels no longer carry "(n)"; the admin
  service tiles now carry counts (ADR 0116's "still no counts" assertion); the calendar's kept block now opens its card,
  not the day list (the day list is one more tap, from the card).
- A kept time is let go with three taps from the calendar (block, button, yes), as a visit is cancelled from its card.

## Alternatives considered

- **A grouped SQL count per list**: one more query per page and a second copy of each list's rules that can drift.
- **The question inside the block on the grid**: too small on a phone, clipped by the week view's scrolling box and by
  neighbouring blocks in lanes.
- **A strip of kept times above the grid**: a second place for the same thing; the card follows the visit's pattern.
- **Linking the block to the ReleaseHeldTime slice's route**: its redirect only knows the waitlist and the day list.

## Rollback

Drop the `Counted` calls in the three controllers (and put "({0})" back in the three labels) to remove the counts.
Point the kept block back at `CalendarController.DayListDayPath` to remove the card; the new actions then go unused.
Nothing touches data.
