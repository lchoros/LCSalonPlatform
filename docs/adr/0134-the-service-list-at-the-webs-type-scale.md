# 0134. The service list at the web's type scale

Status: Decided — owner may veto
Date: 2026-12-09
Issue: the owner, 2026-12-09: **"on mobile app sometimes fonts are way too big on services"**, and later the same day,
of another screen, **"don't make it very big"**.

## Context

The service list (`Screens/ServicesPage.xaml`, pictures `03` to `09`) was compared, size by size, with the web's phone
list (`Features/Booking/ChooseService/Index.cshtml` and `.service-rows` in `Styles/app.css`; Tailwind's `text-sm` is 14,
`text-xs` 12):

| Part | Web | App before | App now |
|---|---|---|---|
| Page heading | `text-2xl` bold, 24 | `Title`, 22 medium (as every app screen) | unchanged |
| Filter chips | `text-sm` semibold, 14 | 14 (13 on the second row), a literal | 14 (13), the scale's steps |
| A chip's count | (a badge, `text-xs`) | 12, a literal | 12, the scale's step |
| Subcategory heading | `text-sm` semibold, 14 | 13 medium | unchanged |
| **Service name** | `text-sm` medium, 14 | **15** medium (`Strong`) | **14** medium (`RowName`) |
| **Price** | `text-sm` semibold, 14 | **15** medium (`Strong`), darker than the name | **14** medium (`RowPrice`), the name's size and weight |
| Length, under the price | `text-xs`, 12 | 13 | 13 |
| "Options: 3" | `text-xs`, 12 | 13 | 13 |
| What the salon wrote, "More" | `text-xs`, 12 | 13, "More" a literal | 13, the scale's step |
| Book | `text-xs` semibold, 12 | 13 medium | 13 medium |
| The circle's letter | `text-xs`, 12 | 12 | 12 |

The app was larger than the web in the name and price (15 to 14) and in everything a step under them (13 to 12). It
was smaller in the heading and the subcategory heading.

**What made it "way too big"**: no part of the page has a large size by mistake (no stray `FontSize`, no heading style
on a row). The cause is in the row:

- the name and the price were both at the size of a sentence (15), the price as heavy as the name and darker, so a row
  read as two loud things side by side;
- at a larger text size the price and length took all the width they wanted in their column, and the name got what was
  left: at 1.3 "Ladies' cut and blow- dry" on three lines, at 2 "Colour" and "Options: 3" one letter a line;
- the Book tag had a fixed height of 32, which would cut its word at the largest sizes;
- on an iPhone the app's "medium" weight is drawn bold (`MediumAttributes`, ADR 0115, until it is looked at on a
  Mac), so names and prices there are heavier than on Android or in the pictures. Not changed here, not seen.

## Decision

- **One type scale, named.** The steps of ADR 0115 are resources in `Styles.xaml` (`TextTitle` 22, `TextHeading` 17,
  `TextBody` 15, `TextLabel` 14, `TextSmall` 13, and `TextMark` 12 for marks: a circle's letter, a chip's count), the
  same values as `Salon.Mobile.Core/Look/TypeScale.cs`. The service list writes no size of its own: its four literals
  became steps or styles (`ChipLabel`, `ChipCount`).
- **The row at the web's scale, on the app's steps**: the name and the price `TextLabel` (14), the same weight, the
  price no longer the louder; the length, "Options", what the salon wrote and Book a step under (13). The web's 12 is
  not used for words one reads; 13 is the app's smallest reading size. Nothing on the screen grew.
- **The row copes with a large text size without switching scaling off**: the name takes two lines and then ends in
  "…" (it is read out whole and shown whole on the next step); the price and the length sit at the right in a column no
  wider than 128 (`RowFigures`), so a long price breaks at its space ("£55.00 –" over "£147.00", "from" over "£38.00")
  rather than squeezing the name; the Book tag is at least 32 high and grows with its word. **No size is capped**: the
  ceiling allowed for the price and the chips was not needed, and would not have helped, since the length under the
  price grows too.

At the ordinary size every price in the demo fits on one line (the widest, the range, is 102 wide in the pictures).

| Text size | The row now |
|---|---|
| ordinary | name and price 14 on one line each; the range on one line |
| 1.3 (`--large-text`) | "Ladies' cut and / blow-dry" on two lines; the range "£55.00 – / £147.00" |
| 1.5 (`--large-text 1.5`) | "Ladies' cut / and blo…"; "Gel / manicure"; prices on one line |
| 2 (`--large-text 2`) | words wrap whole ("Colour", "Options: 3"); "from / £38.00"; the Book tag taller, its word whole |

`--large-text` takes a factor now (`--large-text 1.5`): 1.5 is Android's next step above 1.3, and 2 its largest.

## Tests

`tests/Salon.Tests.Mobile/Look/ServiceListTypeTests.cs`, failing first: the named steps are the Core's scale; each text
style the list wears is a step (`Title`, `Heading`, `Strong`, `Body`, `Muted`, `Small`, `RowName`, `RowPrice`,
`BookTagText`, `ChipLabel`, `ChipCount`, `ServiceDotLetter`); the name and the price are the same size, face and weight
and the length a step under; the name stops after two lines, the price wraps in a bounded column on both kinds of
row, and the Book tag has no fixed height; the list has no size literal; the rows wear the row styles. No existing test
changed.

## Pictures

Replaced for the rows, light: `03` to `06` and `08`, `large-text/03-services`, `colours/sage/03` and `04`. Dark:
`dark/03` to `06` and `08`, `dark/large-text/03-services`, `dark/colours/sage/03-services` and
`dark/colours/charcoal/03-services` (made in the same run as ADR 0127's fourth round, so the dark ones also show the
chosen chip's new edge, as `dark/07` does alone). The others differed only by the spinner's frame, the search field's
caret or one level in 255.

## Not verified

- **A real phone**: Android's own font (Roboto) and its text scaling (non-linear above 1.3 from Android 14), and iOS's
  Dynamic Type and bold "medium" were not seen. The large sizes are the picture run's stand-in on Windows (Segoe UI).
  The 128 column was chosen on Segoe UI widths; Roboto's figures are a little wider, so a range might break on two
  lines at the ordinary size on some phones (still whole, at the right).
- The 2× picture run stops at the time screen (it cannot find a time at that size); the service list itself was seen.

## Rollback

Revert the commits: the row goes back to `Strong` (15) for name and price. Nothing is stored; no API change.
