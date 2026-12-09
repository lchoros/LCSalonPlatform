# 0129. Whole days in the row of days

Status: Decided — owner may veto
Date: 2026-12-09
Issue: on the app's time screen the row of days was a free horizontal scroll of 58-wide tiles, 8 apart, 16 from the
edge. On a 390-wide phone that is 5.3 tiles: the fifth whole, the sixth cut in half at the right edge, and after a
swipe the row could rest anywhere, with a day cut at either end.

## Context

The owner, 2026-12-09: **"I think we should limit number of days on screen on mobile app, or you can handle it nicely,
that one day cut in half?"** The coordinator's rule: **the row of days never rests on a cut day.** The web's row of days
is being changed in another worktree; this is the app's alone.

## Decision

### A whole number of days fills the width

`Salon.Mobile.Core/Look/WholeDays.cs` (pure, tested) decides from the screen's width:

- the margins and gap stay as they were: 16 at each side, 8 between days;
- a tile is never narrower than 58, the width the weekday and the day's number were drawn for, and never under 44,
  a finger's tap; at a larger text size the narrowest tile grows with the text (58 × the phone's text scale; a smaller
  text size does not shrink it);
- as many whole tiles as fit at that width, then all of them widened equally so that they fill the row exactly:
  `count = floor((width − 32 + 8) / (narrowest + 8))`, `tile = (width − 32 − (count − 1) × 8) / count`, at least one.

| Screen width | Ordinary text | Large text (× 1.3, narrowest 75.4) |
|---|---|---|
| 320 (small phone) | 4 × 66.0 | 3 × 90.7 |
| 360 | 5 × 59.2 | 4 × 76.0 |
| 390 (the pictures) | 5 × 65.2 | 4 × 83.5 |
| 412 | 5 × 69.6 | 4 × 89.0 |
| 430 | 6 × 59.7 | 4 × 93.5 |
| 768 (a small tablet) | 11 × 59.6 | 8 × 85.0 |

Fewer, wider days were chosen over shrinking the tiles below 58: the words in them keep their size, and the arrows
already bring in the next days.

### The row snaps to whole days

The row is now a `CollectionView` with a horizontal `LinearItemsLayout`, `SnapPointsType="Mandatory"` and
`SnapPointsAlignment="Start"`: a swipe comes to rest with a day's edge at the row's left edge, and since the tiles fill
the width exactly, the right edge then ends on a whole day too. The tile's width is a resource of the page
(`DayTileWidth`), set when the row's width is known and again whenever it changes (a turned phone, a wider window).

The gap is half a gap of padding at each side of every tile (a `Grid Padding="4,0"` round each tile), and the list's
margin is 12, so the first tile still sits 16 from the edge and the tiles 8 apart. Not the list's own `ItemSpacing`:
on Windows that came out at about 15, and a `Margin` on the template's own root is ignored there, so both were tried
and measured in the pictures and dropped.

### The chosen day in sight, on a whole-day edge

On opening, on a new window of days (the arrows, which ask the server for the next or earlier days as before), and
when the fit changes, the row is scrolled so that the chosen day is whole and as near the middle as the two ends of the
row allow (`WholeDays.FirstShown`: the first day shown is the chosen one less half a row, kept within the row). Since
it is a whole number of days from the start, the row rests on whole days. The arrows are unchanged and remain the hint
that the row goes on; no fade or extra control was added.

### The phone's text size

`Look/TextScale.cs` reads it: Android's `Configuration.FontScale`, iOS's `UIFontMetrics` scaled value of 1, Windows'
text-scale factor (and the picture run's `--large-text`, 1.3).

## Tests

`tests/Salon.Tests.Mobile/Look/WholeDaysTests.cs`, written first: the count and width at 320, 360, 390, 412, 430 and
768, at ordinary and large text, each filling the width exactly and never narrower than the narrowest tile; the
narrowest tile at text scales 0.85 to 2; a window too narrow for a tile still shows one day; the first day shown for
the chosen day at the start, middle and end of a row and with fewer days than fit; and that the page's row is a
`CollectionView` named `DayRow` that snaps to the start of a day, with no spacing of its own, a 12 margin, 4 of
padding round each tile and the tile's width from `DayTileWidth`. No existing test changed.

## Pictures

The light time pictures changed: `11-time`, `12-time-too-early`, `13-time-loading`, `14-time-closed-day` and
`15-time-chosen` (five whole days, 65 wide, where there were 5.3), and of the other kept light sets
`large-text/15-time-chosen` (four whole days, 83.5 wide) and `colours/sage/15-time-chosen`. `14-time-closed-day` now
shows the chosen Saturday in the middle, Thursday to Monday. Nothing else in the light sets changed (the spinner's frame
in `02` and `21`, and one level in 255 in a few pixels of `16` to `20`, as before). The dark sets were made again after
the purple-slate round (ADR 0127) and replaced together.

## Not verified

- **Snapping on Android and iOS, and a real swipe anywhere**: compiled only (the Android target builds with no
  warnings; the iOS target compiles, stopped only by an older analyser rule on `AppDelegate`). The picture run does not
  swipe, so the pictures show the row as it opens and after the arrows, not after a finger lets go. Snap points are
  MAUI's own on all three; how a hard fling lands, and whether it stops on whole days, was not seen.
- The text scale on a real phone (Android's font scale, iOS's Dynamic Type): read in code, not tried on a phone.
- A turned phone or a resized window: the fit is redone on every change of the row's width, not tried by turning.

## Rollback

Revert the commits: the row goes back to the free `ScrollView` of 58-wide tiles. Nothing is stored; no API change.
