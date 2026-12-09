# 0130. Whole days in the row of days on the web

Status: Decided — owner may veto
Tier: 1 (the look of the public time page and the change page; no booking rule, handler or address changes)
Date: 2026-12-09
Issue: the owner on the time page, 2026-12-09 — "I think we should limit number of days on screen … or you can handle
it nicely, that one day cut in half?"

## Context

The row of days on the time page (ADR 0079, 0094) and on the client's change page (ADR 0021) held tiles of a fixed
width (64 px on a phone, 56 px from `sm`) in a row that bled to the screen's edges. On a phone that left five days
and a slice of the sixth: a sliver at 390 px, a third of a tile at 430, half at other widths. A scrolled row also
painted in its own side padding, so after a swipe a few pixels of the days either side showed at the screen's edges.
On a desk the same: 9 days and 40 px of a tenth at 640 px, 11 days and a sliver at 1280.

## Decision

**A whole number of days fills the row exactly, and the row only ever rests on whole days.**

- **The tile takes its width from the row.** The row is a CSS container (`.day-fit`, `container-type: inline-size`);
  a tile is `(100cqi − (days − 1) × gap) / days` wide, with the same 8 px gap as before. The number of days is a
  custom property set by container queries in `rem`, so it follows the row's width and the reader's text size. No
  script sizes anything.
- **The row keeps the page's side margins** (16 px) instead of bleeding to the screen's edges, so nothing of a
  neighbouring day can show beside the first or the last whole one.
- **A swipe comes to rest on a day's edge** (`scroll-snap-type: x mandatory`, each tile `scroll-snap-align: start`,
  no scroll padding). Fourteen days are not a multiple of five: the last rest position is simply the end of the row,
  which shows the last five whole days (the widths add up exactly, so the end is itself a snap position).
- **How many days.** On a phone (below `sm`, tile 5rem = 80 px tall): five from a row of 17rem (a 320 px phone at the
  usual text size) to 25.5rem (a 440 px screen), so five on every ordinary phone; above that as many as keep the tile
  narrower than 4.7rem (6 from a 25.5rem row, 7 from 30.7rem, 8 from 35.9rem); below 17rem as many as keep it at
  least 3rem wide (4 from 13.5rem, 3 from 10rem, 2 from 6.5rem). From `sm` (tile 4rem = 64 px tall): as many as keep
  it at most 3.75rem wide (9 from a 33.5rem row, 10 from 37.75rem, 11 from 42rem). From `sm` the row is at least
  36rem wide at any text size or zoom, because the breakpoint and the counts are both in `rem`; the smaller steps of
  the ladder repeat the phone's 3rem floor only so that no width is left without a rule.

  | Screen (16 px text)         | Row    | Days | Tile (w × h)   |
  |-----------------------------|--------|------|----------------|
  | 320                         | 288 px | 5    | 51.2 × 80      |
  | 360                         | 328 px | 5    | 59.2 × 80      |
  | 390                         | 358 px | 5    | 65.2 × 80      |
  | 412                         | 380 px | 5    | 69.6 × 80      |
  | 430                         | 398 px | 5    | 73.2 × 80      |
  | 480                         | 448 px | 6    | 68 × 80        |
  | 600                         | 568 px | 7    | 74.3 × 80      |
  | 640 (`sm`)                  | 608 px | 10   | 53.6 × 64      |
  | 768                         | 672 px | 11   | 53.8 × 64      |
  | 1024 (two columns, `lg`)    | 576 px | 9    | 56.9 × 64      |
  | 1280                        | 704 px | 11   | 56.7 × 64      |
  | 390 with text at 200 %      | 10.2rem| 3    | 98 × 160       |

- **Large text.** The counts are in `rem`, so a larger default font or browser zoom shows fewer days, still whole,
  with the weekday and the number inside the tile. Tiles have a smaller side padding (4 px) so a long weekday such as
  the Polish "niedz." stays inside a narrow tile. Only where the row is narrower than 6.5rem (a 320 px phone at about
  280 % zoom) does one day fill it and the tile become wider than tall.
- **The chosen day is in view.** `booking-slots.js` already centred the chosen day when the page opens and after a
  tap; it now looks for any `.day-fit` row, and the browser settles that centred position on whole days. The change
  page, which had no script of its own, loads the same module for this one job (its taps are swapped by
  `swap-part.js`, ADR 0103, which keeps the row and its position). A newer tap still wins and the strip is still kept
  across swaps on the time page: that code did not change.
- **The focus ring is drawn inside the tile**: the row clips what stands out of it, now also at its ends.
- **The arrows** are the hint that there are more days; no gradient, no new control. `from=` is untouched.

## Left alone

- `.scroll-row` itself, so the people pills on the change page, the times of a part of the day on a phone and the
  admin's bars still bleed to the screen's edge as before.
- The tile's height (80 px on a phone, 64 px from `sm`), its contents and states, the top line, the times, the card
  and the bottom bar.
- On the change page the tile grows from 64 to 80 px tall on a phone: the same tile as the time page, which is what
  makes five fit there as tall rectangles.

## Consequences

- No day is ever cut, at any phone width, on the desk layouts, or after a swipe.
- Mandatory snapping means a slow drag cannot leave the row between two days; a fling may still travel several days.
- One more small module on the change page (cached; the time page already loads it).

## Not verified

The snapping and container queries were measured in Playwright's Chromium only. Real iPhone Safari (snap after a
momentum fling, `cqi` inside a scroll container) and Android Chrome have not been tried on a device.

## Rollback

Revert the commit: the stylesheet rules, the class on the two `nav` elements and the two lines of `booking-slots.js`
(its selector names `.day-fit`, so it must go back to `.day-strip` with them). Nothing is stored; no address changes.
