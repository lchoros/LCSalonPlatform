# 0127. The app follows the phone's dark setting

Status: Decided — owner may veto
Date: 2026-12-09
Issue: the client app was light only (`App.UserAppTheme = AppTheme.Light`). A client whose phone is set to dark got a
white app, the one bright thing on the screen at night.

## Context

Every colour of the app lived in `Resources/Styles/Colors.xaml`. Since ADR 0122 the ten brand keys were
`{DynamicResource ...}` and rewritten in code when the salon's answer changes its button colour; the twenty-one others
(the page, cards, words, lines, the red of an error) were `{StaticResource ...}`, read once when a page is built.

The brief was to take the dark colours from the web's dark palette. **The web has none**: ADR 0105 lists "a dark page
for clients" and dark mode in the back office as not done, and `Styles/app.css` has no dark block. So the dark page here
is built from a dark look the owner chose (below), Tailwind's gray, slate and red scales and each button colour's own
nine web shades, plus a matt button and a chosen tint per colour. The owner said the same day that the app and the
website may differ where one needs to, so the app's dark page does not wait for the web's and need not match it. The
back office is being given the same dark look in another worktree, so the two should feel like one product.

The owner looked at the dark pictures twice on 2026-12-09, and each time the look was changed the same day:

1. **"for dark theme we may need to change that purple color differently, I think there is some nice technique for
   that, also maybe we don't need that strong purple, more matt or something, as this looks overwhelming a bit".** The
   first version put the colour's pale tint on the full-width buttons and the chosen day, time and face, with dark words:
   large bright areas on a near-black page. Now: matt fills, tonal chosen states, the light tint only for small ink
   (below, "The salon's colour on the dark page").
2. **"maybe different color than full black … e.g. I had blue menu then color on menu items text wasn't white, just
   kind of blue but light … text that nice match it, let's keep it clear".** The second version's page was Tailwind's
   stone-950, near-black, with slate-100 words. Now: **not black: a blue-slate page with matching light words** (below,
   "The dark page"). He then sent a picture of a dark back office he had made: "I did it nicely dark theme so we can get
   similar dark purple I guess and text". The page, cards, edges and words are taken from it (colours sampled from the
   picture, then held to the contrast floors); where it uses blue as its accent, the app uses the salon's colour. He
   also wondered about more colours for icons; the coordinator decided no: icons stay one colour.

## Decision

### It follows the phone, and there is no switch in the app

- The app wears the phone's own light or dark setting, and changes while it is open when the phone switches (MAUI's
  `Application.RequestedThemeChanged`). Nothing to choose, nothing to remember, the same as every other app on the
  phone. **A switch inside the app (light, dark, as the phone) is left out as the simpler choice; the owner may want
  one.** It would be one setting in `Preferences` and a row somewhere, and `SalonLook.FollowPhone` already takes the
  answer.
- **How**: the same path the salon's colour already takes (ADR 0122), not `AppThemeBinding`. An `AppThemeBinding`
  holds two fixed values in the XAML; the brand keys change at run time with the salon's answer, so they would have
  needed a binding per key per colour, or a second mechanism beside the first. Instead:
  - `Salon.Mobile.Core/Look/PagePalettes.cs` holds the page's 21 colours for light and dark; `BrandPalettes.For(name,
    theme)` gives a salon colour's ten shades for either, and `BrandFills.For` its six fills (below). `SalonLook`
    (Core, tested) follows both the salon's answer and the phone (`FollowPhone`), and says every colour under its key
    (`Resources`, 37 keys).
  - `Look/SalonColours.cs` reads `Application.RequestedTheme` at start-up, writes the 37 keys into the application's
    resources, and again on `SalonLook.Changed` and on `RequestedThemeChanged`, on the UI thread.
  - **Every colour in every page and style is now a `{DynamicResource ...}`**; `White` is renamed `Surface` (a white
    field on a dark page is not white). The three unused brushes in `Colors.xaml` are gone. `Colors.xaml` still starts
    as the light page and the purple, value for value.
- A picture run is always light, whatever the desk is set to, so the kept pictures never change with it; `--dark`
  makes it dark (below). Outside a picture run `UserAppTheme` is left alone, which is "as the phone".

### The dark page: navy-slate, not black

The light page is unchanged. The dark one is a deep navy-slate taken from the owner's own dark back office: the same for
every salon colour (six colours on six tinted pages would be six looks to keep right), with off-white words of a cool
cast that match it, not pure white, and slate grey for hints. With the light key it replaces, and the second version it
changed:

| Key | Light | Dark, second version (stone) | Dark, now (navy-slate) |
|---|---|---|---|
| `Page` (behind everything, the sheets) | stone-50 `#FAFAF9` | stone-950 `#0C0A09` | `#0D1420` (the reference's page) |
| `CardFill` (grey cards, the morning/afternoon bar) | slate-100 `#F1F5F9` | stone-900 `#1C1917` | `#131B2A` (the reference's cards) |
| `Surface` (fields, chips, tiles, times, faces, white cards, the bottom bar) | white `#FFFFFF` | stone-800 `#292524` | `#1B2537` (a step lighter than a card) |
| `Line` (hairlines between rows) | slate-200 | slate-700 `#334155` | `#243049` (the reference's thin edges) |
| `LineStrong` (edges of fields, chips, times) | slate-300 | slate-500 | slate-500 `#64748B` (unchanged) |
| `Ink` (titles, names, values) | slate-800 | slate-100 `#F1F5F9` | gray-200 `#E5E7EB` |
| `InkSoft` (sentences, labels) | slate-700 | slate-200 `#E2E8F0` | gray-300 `#D1D5DB` |
| `MutedInk` / `Faint` / `Disabled` | slate-500 / -400 / -300 | slate-400 / -500 / -600 | slate-400 / -500 / -600 (unchanged) |
| `WaitingFill` / `WaitingInk` (a button not yet allowed) | slate-200 / -500 | slate-800 `#1E293B` / slate-400 | `#263247` (a step above the bottom bar) / slate-400 |
| `CountFill` / `CountInk` | stone-100 / -600 | stone-700 `#44403C` / stone-300 `#D6D3D1` | slate-700 `#334155` / slate-300 `#CBD5E1` |
| `PaleInk` / `PaleLine` | stone-500 / -200 | stone-400 `#A8A29E` / stone-700 `#44403C` | slate-400 `#94A3B8` / `#243049` |
| `Danger` / `DangerSoft` / `DangerStrike` | red-700 / -50 / -500 | red-400 / -950 / -500 | red-400 / -950 / -500 (unchanged) |
| `DangerEdge` (the dashed edge of a day with no times) | red-300 | red-700 `#B91C1C` | red-600 `#DC2626` (red-700 is under 3 to 1 on a page that is no longer black) |
| `Free` (a day with times) | emerald-500 | emerald-500 | emerald-500 (unchanged) |

Read from the reference picture: page `#0D1420`, cards `#131B2A`, thin edges `#243049`, words `#DEE2E6`, hints
`#6C757D`, tags `#1B2D48` with light blue words. Two were not taken as they are: the hints are 3.7 to 1 on its cards,
under the 4.5 floor, so hints stay slate-400 (6.7); and the reference's fields are the card's own colour with an edge,
where the app keeps fields, chips and tiles a step lighter than a card, because on a dark page nearer is lighter and the
chosen part of the day is a `Surface` tab raised out of the `CardFill` bar (1.12 to 1; equal colours would hide it). The
reference's tags, a deep tint with light accent words, are the app's chosen chip (`ChosenChipFill` with the pale `soft`
words); its blue accent is the salon's colour, the light tint as ink.

The page's own words, on the page / a grey card / a tile: `Ink` 14.9 / 13.9 / 12.4, `InkSoft` 12.5 / 11.7 / 10.4,
`MutedInk` 7.2 / 6.7 / 6.0. The waiting button's words 5.0; a chip's count 7.0; the red message 5.8; a wrong field's
red edge 5.6; the free-day mark 6.1; the strike 4.1; the closed day's dashed edge 3.8; field edges 3.9 on the page and
3.2 round a tile. A test says the dark page, cards and tiles are blue-grey (hue 200 to 235, saturation over 20 %), not
black (at least 1.12 to 1 against black; stone-950 was 1.07), and that `Ink` and `InkSoft` are a cool off-white, not
pure white.

**Second version, changed:** the stone-950 near-black page with slate-100 words, which the owner wanted lifted off
black and given matching, softer words. An in-between slate-900 page (`#0F172A`, slate-800 tiles) was made and looked at
the same day, then replaced by the reference's colours. Android's status and navigation bars take the `Page` key
(`Look/SystemBars.cs`), so they follow with no change of their own.

### The salon's colour on the dark page

**The rule: on the dark page no large area is bright. Large fills are matt, chosen states are tonal, and the light tint
is kept for small ink.** The six colours themselves are too dark to read as words on a dark page (purple 3.0 to 1 on near-black,
charcoal 1.9), and a light tint is too bright to fill a full-width button. So the colour has two jobs on the dark page,
under separate keys:

- **Small ink: the light tint.** Links ("More", "Privacy notice", "Manage this booking"), the Book tag's words and
  edge, rings round faces, the letter in its circle, the arrows, the spinners, the done and offline marks, the box of a
  ticked box: `Brand`, which on the dark page is the colour's light `line` shade. Resting and warmed edges (outlined
  buttons, day tiles, the arrows' rings, the Book tag) take its `pale` shade, quieter, as the reference's edges are.
  The dark `deep` shade is the soft wash (the letter's, done and offline circles) with the pale `soft` shade as words on it; the misty
  wash behind a row's options is half way from `deep` to the page (`BrandPalettes.OnDark`).
- **Large fills: a matt mid tone** (`ButtonFill`, `ButtonFillBusy`; `Salon.Mobile.Core/Look/BrandFills.cs`): the main
  button of each step (Continue, Send code, Confirm booking, Try again, Book, Book another appointment). Each colour's
  own hue (its web brand shade's), its saturation halved and no more than 30 %, its lightness set so that near-white
  words (slate-50, the dark `OnBrand`) read at about 4.9 to 1 and the button stands off the page at about 3.6 to 1;
  busy is a step darker (5.5 and 3.2). Every colour reaches 3 to 1 against the page this way, charcoal included,
  so no button needed an extra edge.
- **Chosen states: tonal** (`ChosenFill`, `ChosenEdge`, `ChosenChipFill`): the chosen day, time, face and chip are a
  deep tone of the colour (its own saturation up to 40 %, luminance 0.065) with the light tint as their edge and
  near-white words (the chip keeps its pale `soft` words). On the stone page the chosen fill was the colour's `deep`
  shade; on a blue-grey tile that is the tile's own darkness (1.0 to 1 in blue and charcoal), so the chosen tone is
  now a little lighter than a tile (1.7 to 1) and darker than the button.
- **In the light all of these are the colour itself**, value for value as before: `ButtonFill` and `ChosenFill` and
  `ChosenEdge` are `Brand`, `ButtonFillBusy` is `BrandStrong`, `ChosenChipFill` is `BrandSoft`, `OnBrand` and
  `TickMark` white.

The waiting (not yet allowed) Continue is `#263247` with slate-400 words: a step above the bottom bar, darker and greyer
than the ready button (2.5 to 1 between the two fills), and its words are grey, not near-white.

| Key, purple | Light (unchanged) | Dark, first version | Dark, second version | Dark, now |
|---|---|---|---|---|
| `Brand` (small ink) | `#5B3FE0` | `#A19AF3` (also the button) | `#A19AF3` | `#A19AF3` |
| `OnBrand` (words on a fill) | `#FFFFFF` | `#241F6B` | `#F8FAFC` | `#F8FAFC` |
| `ButtonFill` / `ButtonFillBusy` | `#5B3FE0` / `#4A30C4` | (`Brand` / `BrandStrong`: `#A19AF3` / `#C6C1F9`) | `#6A5CA7` / `#61559E` | `#7064AC` / `#685BA7` |
| `ChosenFill` / `ChosenEdge` | `#5B3FE0` / `#5B3FE0` | `#A19AF3` / `#A19AF3` | `#241F6B` / `#A19AF3` | `#493C8B` / `#A19AF3` |
| `ChosenChipFill` | `#E7E5FD` | (`BrandSoft`, `#241F6B`) | (`BrandSoft`, `#241F6B`) | `#493C8B` |
| `BrandEdge` / `BrandLine` | `#C6C1F9` / `#A19AF3` | `#6D5CE8` | `#6D5CE8` | `#6D5CE8` |
| `BrandMist` (half way from `deep` to the page) | `#F4F3FE` | `#18153A` | `#18153A` | `#191A46` |
| `TickMark` | `#FFFFFF` | (`OnBrand`, `#241F6B`) | `#241F6B` | `#241F6B` |

The others, button / busy / chosen: lavender `#70698F` / `#696185` / `#4B4078`, sage `#597468` / `#536B61` /
`#2E4F40`, blue `#597188` / `#52687E` / `#2D4B68`, rose `#8C6271` / `#825B68` / `#71354A`, charcoal `#6A6E75` /
`#62666D` / `#434953`.

**First version, changed:** the first version gave buttons, the chosen day, time and face the light tint with the
colour's deep shade as words ("a light colour with dark words", as Material's dark theme does). It read well (5.7 to 1
and up) but made large bright areas, which the owner found overwhelming.

**Contrast, by calculation, in `tests/Salon.Tests.Mobile/Look/DarkContrastTests.cs`**, every colour in both settings
(WCAG AA: 4.5 to 1 for words, 3 to 1 for edges and large marks; no floor lowered). Dark figures, on the navy-slate page:

| Colour | Words on the button / busy | Button / busy against the page | Ready against waiting | Words / chip name on a chosen thing | Chosen against a tile | Chosen edge on its fill | The tint as words on the page / a card / a tile / its soft wash / the options' wash | Softer edges on the page / a tile / a card / the options' wash |
|---|---|---|---|---|---|---|---|---|
| purple | 4.89 / 5.51 | 3.61 / 3.20 | 2.52 | 8.72 / 7.39 | 1.69 | 3.66 | 7.41 / 6.92 / 6.17 / 5.68 / 6.60 | 3.82 / 3.18 / 3.57 / 3.40 |
| lavender | 4.89 / 5.50 | 3.61 / 3.21 | 2.52 | 8.71 / 7.52 | 1.69 | 4.29 | 8.69 / 8.12 / 7.24 / 7.10 / 7.94 | 3.80 / 3.17 / 3.55 / 3.47 |
| sage | 4.87 / 5.51 | 3.62 / 3.20 | 2.53 | 8.69 / 7.51 | 1.69 | 4.24 | 8.60 / 8.03 / 7.16 / 7.09 / 7.85 | 3.81 / 3.17 / 3.56 / 3.48 |
| blue | 4.85 / 5.51 | 3.64 / 3.20 | 2.54 | 8.66 / 7.47 | 1.70 | 4.28 | 8.72 / 8.15 / 7.26 / 7.09 / 7.94 | 3.76 / 3.14 / 3.52 / 3.43 |
| rose | 4.89 / 5.51 | 3.60 / 3.20 | 2.52 | 8.69 / 7.47 | 1.69 | 4.18 | 8.49 / 7.93 / 7.07 / 6.99 / 7.84 | 3.79 / 3.16 / 3.54 / 3.50 |
| charcoal | 4.90 / 5.51 | 3.60 / 3.20 | 2.52 | 8.66 / 7.14 | 1.70 | 3.45 | 7.03 / 6.57 / 5.85 / 6.77 / 6.90 | 3.81 / 3.18 / 3.56 / 3.74 |

The tick on its box: 5.68 (purple) and up. Closest to the 3 to 1 floor: the soft edges round a tile (3.14 in blue to
3.18) and charcoal's chosen edge (3.45).

The same tests check the light setting for the pairs it has always kept (words on a button, the colour as words, the
ring against the page), and the page's own words in both. **Four light pairs fall short and were left as they are**,
since the light look is not this change's to alter: grey words in a grey card (`MutedInk` on `CardFill`, 4.3), the
waiting button (slate-500 on slate-200, 3.9; `Colors.xaml` said 4.8, which is against white, and now says both), the
edges of fields, chips and times (slate-300, 1.4), and the green mark of a free day (2.5). The dark page keeps all four
(a test says so). The light soft edges (`BrandEdge`, 1.7 on white for the purple) are the web's own.

Other tests: `PhoneThemeTests` (a new look is light; dark puts on both dark sets and raises one change; the same
setting again changes nothing and light again is the light exactly; a salon's answer on a dark phone is worn dark and
remembered by name; the 37 keys once each in both settings; the dark shades are the light ones turned round; in the
light every fill is the colour itself for all six; the purple's dark fills and wash written out; the light page's
21 values written out; `Colors.xaml` starts as the light page and the fills under every key; every fill key is worn by
a page; no page or style names a colour key as a `StaticResource`, writes a colour of its own, or fills a background
with `Brand` or `BrandStrong`). The XAML checks failed before the pages were changed. `DarkContrastTests` also checks,
for all six, that the dark button is matt (its web hue within 4 degrees, saturation no more than half the web's and
30 %), a mid tone (luminance under 0.2), busy a step darker; that a chosen thing is darker than the button, lighter
than a tile and at least 1.5 to 1 off it, with an edge at 3 to 1 on it, the chip the same; and that the page is
blue-grey, not black, with cool off-white words.

While the PR was open, tests new in it were changed for the owner's two rounds of feedback, none of them loosened at a
contrast floor: words on a button are checked on `ButtonFill` and `ButtonFillBusy` (and on `ChosenFill`) instead of on
`Brand` and `BrandStrong`; the dark `OnBrand` is slate-50, no longer the deep shade; the list of keys has the six fills;
the purple's written-out dark values and misty wash follow the new page; "a chosen thing is the deep tint, luminance
under 0.05" became "darker than the button, lighter than a tile, 1.5 to 1 off it", because the deep tint was lost on a
blue-grey tile.

### Things that were wrong in the first dark pictures

- **The tick in a ticked box** was WinUI's own near-white on the pale purple, 2.3 to 1. On Windows the tick now takes
  `TickMark` (`Look/WindowsTick.cs`: one brush for every box, recoloured with the rest), the deep tint on the dark page
  and white, as before, on the light one. The box itself is small and keeps the light tint. Android and iOS draw their
  own ticks; not seen.
- Nothing else: no white box was left behind, no edge vanished, no light icon sat on light.

### Android's bars

`Look/SystemBars.cs`, Android only: the page's colour behind the status and navigation bars (the window's background,
which is what shows there from Android 15, and the bars' own colour before it) and dark or light icons on them, at
start and on every change. Before, the status bar wore `colorPrimaryDark`, purple, in both settings. iOS draws its
bars over the page with the system's own icons and needs nothing.

### Pictures (`--dark`)

- `--shots <folder> --dark` is the phone set to dark. It combines with `--large-text`, `--colour <name>` and `--live`
  as the others do. Kept in `docs/mobile/screens/dark/`: all 24, and a few of `--dark --large-text`, `--dark --colour
  sage` and `--dark --colour charcoal` (charcoal is the hard one on a dark page).
- **The default light set is unchanged.** Made again with the finished build twice and compared pixel by pixel with
  the kept set: `02-services-loading` and `21-details-sending` differ in the spinner's frame only, as ADR 0122 found.
  Besides those, one run was byte-identical in the other 22; the other differed in three (`07`, `08`, `09`) by **one
  level in 255, in 2 to 28 anti-aliased pixels at the edge of a purple shape** (an outlined button's corner, the
  options' wash, the Book button's corner in the sheet). Two runs part way through showed the same in nine. Before the
  change one run matched in all 24, so the variation is likely new: brushes now made in code on every page, and the
  sheet's and wash's fade finishing a frame apart. The cause was not pinned down; nothing that size can be seen, and
  none of the kept pictures was replaced.
- `large-text/22-code.png` was replaced: it changed for the reason below.
- **After the owner's feedback** the dark sets were made again and the kept ones replaced where the change shows (every
  picture with a main button or a chosen day, time or face: 26 of 36). `02`, `07` and `08` were kept as they were: they
  differed only in the spinner's frame and by one or two levels in 255 in a few pixels. A light run with the same build
  again matched the kept light set (spinner frames, and one level in 255 in one or two pixels of `17` to `20`).
- **After the owner's second feedback** (not black; then the reference picture) every dark picture changed and all 36 were replaced; a blue run
  was also looked at, not kept. A light run with that build matched the kept light set again (one level in 255 in 1
  to 28 pixels of `07` to `10` and `14`).

### The masked number on one line (ADR 0115, "Not done")

"We've texted a 6-digit code to •••• ••• 123" broke after "•••• •••" at large text, leaving "123." alone on the next
line. `CodeScreen` now makes the spaces in the masked number non-breaking. A server's mask without spaces
(`+44•••••••123`) is shown as sent. **One existing assertion changed by decision, not loosened**:
`CodeScreenTests.It_says_where_the_code_went` now expects `"... to +44 •••• ••• 789. It is valid for 10
minutes."`; a new theory covers both forms of mask. No words changed in either language.

## Consequences

- A client on a dark phone gets a dark app in the salon's own colour, and it follows the phone at once.
- A new colour key needs a light and a dark value in `PagePalettes`, and the tests then check its pairs. A seventh
  button colour gets its dark shades from its own web shades without a line of its own.
- Charcoal on the navy-slate page: its chosen day, time, face and chip are a mid grey (`#434953`), lighter than a tile
  with a light grey edge, so they read as chosen by fill and edge. Its letter, done and offline circles keep the
  near-black `deep` shade, darker spots on the blue page; small, and the letter or mark on them reads (6.8 to 1).
- A seventh button colour also needs its button, busy and chosen fills in `BrandFills` (a missing one falls back to
  the purple's, and the tests over `BrandPalettes.All` would fail on its hue).
- The light theme and the dark theme now use the salon's colour differently on purpose: in the light one value is both
  fill and ink; in the dark the fill is matt and the ink is the light tint. The app and the website may differ where
  one needs to (owner, 2026-12-09).

## Not verified

- **Android and iOS running**, in either setting: no emulator, phone or Mac here. The Android target compiles with no
  warnings. Not seen: the switch while the app is open (`RequestedThemeChanged` is MAUI's own event, and the activity
  keeps `ConfigChanges.UiMode` so it is not restarted), the status and navigation bars, Android's and iOS's own ticks
  in a ticked box, and the text cursor and selection handles (Android's `colorAccent`, still purple).
- The splash screen and the app icon stay purple in both settings (ADR 0122).
- **Windows following the desk's own setting** without `--dark` was not tried by switching the desk; the picture runs
  set `UserAppTheme` and so prove the colours, not the following.
- Whether the matt buttons and the navy-slate page are calm enough to the owner's eye: chosen by rule and calculation,
  looked at in the pictures, not yet seen by him on a phone. Phone screens (OLED) show a near-black navy differently from the
  desk's screen used for the pictures.

## Rollback

Revert the commits. Put back `UserAppTheme = AppTheme.Light` alone to keep the new code but stay light: every page
then wears the light set exactly as before. Nothing is stored; no API change.
