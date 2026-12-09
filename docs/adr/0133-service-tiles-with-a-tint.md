# 0133. Service tiles with a tint of the salon's own colour

Status: Decided — owner may veto
Date: 2026-12-09
Issue: the owner, 2026-12-09 — "on the website please also add on service some colors instead of just purple letters
so it will look much better; I know photo will be there by the end but just add some texture there as on mobile app";
then, the same day, later: "for light theme let's keep purple consistent everywhere for now, I think I introduced too
much chaos, so let's keep consistent purple as it was on website on light theme".

## Context

Every row of the public list of services (`/book`, ADR 0094) starts with a 32 px circle: the service's picture (ADR
0100) or, without one, its first letter on the flat pale brand wash (`.service-dot`, ADR 0080). With few pictures the
list is a column of identical pale circles and reads flat. The client app's demo shows soft coloured fades there
(ADR 0119, `docs/mobile/screens/03-services.png`).

The first brief asked for a set of six to eight separate soft colours (sage, rose, blue, sand, teal…). Eight such tints
were drawn and checked for contrast; before they were committed the owner changed direction: the light pages stay
purple — more precisely, the salon's own button colour (ADR 0105) — everywhere. So the tiles get **texture within the
salon's colour**, not a palette of their own.

## Decision

- **Four quiet variations of the salon's colour**, drawn only from the existing `--color-brand-*` shades, so with the
  default colour every tile is purple and a salon that picked sage gets sage. Each is a soft fade between two light
  shades with a white sheen at the top left (a radial gradient) and a 1 px inner ring:

  | `data-tint` | Fade (angle) | Ring | Letter | Look |
  |---|---|---|---|---|
  | 1 | mist → edge (135°) | line | strong | a pale bead with a fine coloured outline |
  | 2 | soft → edge (160°) | mist | strong | the palest, closest to the old circle |
  | 3 | edge → line (135°) | edge | deep | the richest, a soft marbled sphere |
  | 4 | line → soft (180°) | soft | deep | darker at the top, a little "pressed in" |

  In the purple: mist `#f4f3fe`, soft `#e7e5fd`, edge `#c6c1f9`, line `#a19af3`, strong `#4a30c4`, deep `#241f6b`.
- **Which one a row wears is steady and means something**: the category it is filed in (the subcategory when it is in
  one), so the rows of a category match and a list reads in groups; a service without a category takes its own name's
  (a row of options, the title they share). `ServiceTint` (`Salon.Web.Framework/Ui`) takes the first four bytes of the
  SHA-256 of the trimmed, lower-cased name, little-endian, modulo 4, plus 1 — never `string.GetHashCode`, which changes
  per process. The name, not the id, so it is the same in every salon, survives a re-seed, and can be pinned by tests;
  renaming a category may change its variation. The handler of `Booking/ChooseService` puts it on `BookableEntry.Tint`;
  the view only writes `data-tint="@entry.Tint"` on the letter's span. Among a few standard ways of reading the hash
  this one gives the pilot salon's seven categories (Kids, Men, Women, Brows, Eyelashes, Waxing, Beauty, in the order
  the list shows them) no two neighbours alike: Kids 3, Men 1, Women 3, Brows 2, Eyelashes 1, Waxing 4, Beauty 2.
- **Drawn by the stylesheet only**: `.service-dot[data-tint]` and one small block per variation in `Styles/app.css`,
  each setting `--tint-angle`, `--tint-from`, `--tint-to`, `--tint-ring` and `--tint-ink`. No inline `style`, no image
  file, nothing external.
- **Contrast**: each variation's letter is at 4.5:1 or better on both ends of its fade in all six button colours
  (purple, lavender, sage, blue, rose, charcoal; the lowest is 4.9:1, strong on edge in purple and in blue). The sheen only lightens,
  so it only raises the contrast of a dark letter. `ServiceTintStylesheetTests` (architecture) fails when a variation the
  helper can pick has no block, uses anything but a brand shade or an angle, or drops below 4.5:1 in any colour on offer.
- **Unchanged**: a row with a picture (no `data-tint`, the same `<img>`), the size, shape, position and letter of every
  tile (32 px; the letter stays the accessible fallback, `aria-hidden`, the name beside it), the "More" sheet (it shows
  a picture when there is one and, as before, no tile without one), the admin list's thumbnails, staff faces
  (`AvatarTagHelper`), the booking API and the client app. The letter circle exists on no other public page.

## Consequences

- Rows of a category share a look and neighbouring categories usually differ; with four variations two categories
  will often share one (in the pilot, Kids and Women, Men and Eyelashes, Brows and Beauty), which is acceptable because
  they are never next to each other in its list.
- The variations are deliberately close: at arm's length the list is one colour with some depth, not a pattern. If the
  owner finds them too alike, one variation for every tile is a one-line change (`ServiceTint.Count = 1`, one block).
- No migration, no setting, no new string, no contract change.
- `ServicePhotoTests`' reading of the letter span now allows the new attribute after `aria-hidden` (same intent: the
  picture or the letter of each row, in order).

## Alternatives considered

- **Eight separate soft colours** (sage `#e8f1e9→#bfd8c6`, rose `#fbe9ee→#efc4d0`, blue, lavender, sand, teal,
  apricot, plum, each with its own dark letter): drawn and contrast-checked, dropped on the owner's later word before
  they were committed.
- **One richer purple treatment for every tile**: simpler, but a long list stays a column of identical circles; four
  variations by category also say where a group starts. Kept as the fallback above.
- **Picking by position** (first category in use gets 1, the next 2…): never two neighbours alike, but "Book with
  Anna" or a filter changes what is in use, so a category would change its look between pages.
- **The category's id**: steady inside one salon, but different in every salon and after a re-seed, and not testable
  by fixed values.

## Rollback

Revert the PR. Nothing is stored; the tiles go back to the flat pale circle.
