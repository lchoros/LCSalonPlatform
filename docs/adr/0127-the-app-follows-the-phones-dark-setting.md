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
is built from what the web's pages do use, Tailwind's stone, slate and red scales and each button colour's own nine
web shades, plus a matt button per colour (below). The owner said the same day that the app and the website may differ
where one needs to, so the app's dark page does not wait for the web's and need not match it.

**Owner feedback on the first version (2026-12-09)**, on its dark pictures: "for dark theme we may need to change that
purple color differently, I think there is some nice technique for that, also maybe we don't need that strong purple,
more matt or something, as this looks overwhelming a bit". The first version put the colour's pale tint on the full-width
buttons and the chosen day, time and face, with dark words: large bright areas on a near-black page. That is what was
overwhelming. It was changed the same day (below, "The salon's colour on the dark page").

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
    theme)` gives a salon colour's ten shades for either, and `BrandFills.For` its five fills (below). `SalonLook`
    (Core, tested) follows both the salon's answer and the phone (`FollowPhone`), and says every colour under its key
    (`Resources`, 36 keys).
  - `Look/SalonColours.cs` reads `Application.RequestedTheme` at start-up, writes the 36 keys into the application's
    resources, and again on `SalonLook.Changed` and on `RequestedThemeChanged`, on the UI thread.
  - **Every colour in every page and style is now a `{DynamicResource ...}`**; `White` is renamed `Surface` (a white
    field on a dark page is not white). The three unused brushes in `Colors.xaml` are gone. `Colors.xaml` still starts
    as the light page and the purple, value for value.
- A picture run is always light, whatever the desk is set to, so the kept pictures never change with it; `--dark`
  makes it dark (below). Outside a picture run `UserAppTheme` is left alone, which is "as the phone".

### The dark page (Tailwind, a step from the other end)

The light page is unchanged. The dark one, with the light key it replaces:

| Key | Light | Dark |
|---|---|---|
| `Page` (behind everything, the sheets) | stone-50 `#FAFAF9` | stone-950 `#0C0A09` |
| `CardFill` (grey cards, the morning/afternoon bar) | slate-100 `#F1F5F9` | stone-900 `#1C1917` |
| `Surface` (fields, chips, tiles, times, faces, white cards, the bottom bar) | white | stone-800 `#292524` |
| `Line` / `LineStrong` (hairlines / edges of fields, chips, times) | slate-200 / slate-300 | slate-700 / slate-500 |
| `Ink` / `InkSoft` / `MutedInk` / `Faint` | slate-800 / -700 / -500 / -400 | slate-100 / -200 / -400 / -500 |
| `WaitingFill` / `WaitingInk` (a button not yet allowed) | slate-200 / slate-500 | slate-800 / slate-400 |
| `CountFill` / `CountInk` / `PaleInk` / `PaleLine` | stone-100 / -600 / -500 / -200 | stone-700 / -300 / -400 / -700 |
| `Danger` / `DangerSoft` / `DangerEdge` / `DangerStrike` | red-700 / -50 / -300 / -500 | red-400 / -950 / -700 / -500 |
| `Free` (a day with times) | emerald-500 | emerald-500 |

On a dark page nearer is lighter, so the order is page, then grey cards, then the things on them; the chosen part of
the day is a `Surface` tab raised out of the `CardFill` bar, as the white tab is on the light page.

### The salon's colour on the dark page

**The rule: on the dark page no large area is bright. Large fills are matt, chosen states are tonal, and the light tint
is kept for small ink.** The six colours themselves are too dark to read as words on near-black (purple 3.0 to 1,
charcoal 1.9), and a light tint is too bright to fill a full-width button. So the colour has two jobs on the dark page,
under separate keys:

- **Small ink: the light tint.** Links ("More", "Privacy notice", "Manage this booking"), the Book tag's words and
  edge, rings round faces, the letter in its circle, the arrows, the spinners, the done and offline marks, the box of a
  ticked box: `Brand`, which on the dark page is the colour's light `line` shade. Resting and warmed edges take its
  `pale` shade; the dark `deep` shade is the soft wash (a chosen chip, the letter's, done and offline circles) with the
  pale `soft` shade as words on it; the misty wash behind a row's options is half way from `deep` to the page, the one
  shade not on the web (`BrandPalettes.OnDark`).
- **Large fills: a matt mid tone** (`ButtonFill`, `ButtonFillBusy`; `Salon.Mobile.Core/Look/BrandFills.cs`): the main
  button of each step (Continue, Send code, Confirm booking, Try again, Book, Book another appointment). Each colour's
  own hue (its web brand shade's), its saturation halved and no more than 30 %, its lightness set so that near-white
  words (slate-50, the new dark `OnBrand`) read at about 5.4 to 1 and the button stands off the page at about 3.5 to 1;
  busy is a step darker. Every colour reaches 3 to 1 against the page this way, charcoal included, so no button needed
  an extra edge.
- **Chosen states: tonal** (`ChosenFill`, `ChosenEdge`): the chosen day, time and face are the colour's deep tint with
  the light tint as their edge and near-white words, as a chosen chip already was, not a pale filled block.
- **In the light all of these are the colour itself**, value for value as before: `ButtonFill` and `ChosenFill` and
  `ChosenEdge` are `Brand`, `ButtonFillBusy` is `BrandStrong`, `OnBrand` and `TickMark` white.

The waiting (not yet allowed) Continue stays slate-800 with slate-400 words, so it is darker and greyer than the ready
button (2.6 to 1 between the two fills) and its words are grey, not near-white.

| Key, purple | Light (unchanged) | Dark, first version | Dark, now |
|---|---|---|---|
| `Brand` (small ink) | `#5B3FE0` | `#A19AF3` (also the button) | `#A19AF3` |
| `OnBrand` (words on a fill) | `#FFFFFF` | `#241F6B` | `#F8FAFC` |
| `ButtonFill` / `ButtonFillBusy` | `#5B3FE0` / `#4A30C4` | (the button was `Brand` / `BrandStrong`: `#A19AF3` / `#C6C1F9`) | `#6A5CA7` / `#61559E` |
| `ChosenFill` / `ChosenEdge` | `#5B3FE0` / `#5B3FE0` | (`#A19AF3` / `#A19AF3`) | `#241F6B` / `#A19AF3` |
| `TickMark` | `#FFFFFF` | (`OnBrand`, `#241F6B`) | `#241F6B` |

The matt buttons of the others: lavender `#6A6286` / `#625B7C`, sage `#546D61` / `#4D655A`, blue `#536A7F` /
`#4D6276`, rose `#845C69` / `#7A5562`, charcoal `#63676F` / `#5C6066`.

**First version, changed:** the first version gave buttons, the chosen day, time and face the light tint with the
colour's deep shade as words ("a light colour with dark words", as Material's dark theme does). It read well (5.7 to 1
and up) but made large bright areas, which the owner found overwhelming.

**Contrast, by calculation, in `tests/Salon.Tests.Mobile/Look/DarkContrastTests.cs`**, every colour in both settings
(WCAG AA: 4.5 to 1 for words, 3 to 1 for edges and large marks; no floor lowered). Dark figures:

| Colour | Words on the button / busy | Button / busy against the page | Ready against waiting | Words on a chosen thing | The tint as words on the page / a field / its soft wash | Chosen edge on its deep fill |
|---|---|---|---|---|---|---|
| purple | 5.42 / 6.08 | 3.48 / 3.11 | 2.58 | 13.53 | 7.93 / 6.09 / 5.68 | 5.68 |
| lavender | 5.42 / 6.07 | 3.48 / 3.11 | 2.58 | 14.41 | 9.31 / 7.15 / 7.10 | 7.10 |
| sage | 5.37 / 6.04 | 3.52 / 3.13 | 2.60 | 14.55 | 9.20 / 7.07 / 7.09 | 7.09 |
| blue | 5.37 / 6.04 | 3.51 / 3.13 | 2.60 | 14.35 | 9.34 / 7.17 / 7.09 | 7.09 |
| rose | 5.40 / 6.08 | 3.50 / 3.11 | 2.59 | 14.53 | 9.09 / 6.98 / 6.99 | 6.99 |
| charcoal | 5.42 / 6.05 | 3.48 / 3.12 | 2.58 | 16.99 | 7.52 / 5.78 / 6.77 | 6.77 |

Softer edges (outlined buttons, day tiles, the Book tag) on the page / a field / a grey card: 4.03 to 4.09 / 3.09 to
3.14 / 3.57 to 3.62 for all six. The tick on its box: 5.68 (purple) and up.

The same tests check the light setting for the pairs it has always kept (words on a button, the colour as words, the
ring against the page), and the page's own words in both. **Four light pairs fall short and were left as they are**,
since the light look is not this change's to alter: grey words in a grey card (`MutedInk` on `CardFill`, 4.3), the
waiting button (slate-500 on slate-200, 3.9; `Colors.xaml` said 4.8, which is against white, and now says both), the
edges of fields, chips and times (slate-300, 1.4), and the green mark of a free day (2.5). The dark page keeps all four
(a test says so). The light soft edges (`BrandEdge`, 1.7 on white for the purple) are the web's own.

Other tests: `PhoneThemeTests` (a new look is light; dark puts on both dark sets and raises one change; the same
setting again changes nothing and light again is the light exactly; a salon's answer on a dark phone is worn dark and
remembered by name; the 36 keys once each in both settings; the dark shades are the light ones turned round; in the
light every fill is the colour itself for all six; the purple's dark fills written out; the light page's 21 values
written out; `Colors.xaml` starts as the light page and the fills under every key; no page or style names a colour key
as a `StaticResource`, writes a colour of its own, or fills a background with `Brand` or `BrandStrong`). The XAML checks
failed before the pages were changed. `DarkContrastTests` also checks, for all six, that the dark button is matt (its
web hue within 4 degrees, saturation no more than half the web's and 30 %), a mid tone (luminance under 0.2), busy a
step darker, a chosen thing the deep tint (luminance under 0.05) with an edge at 3 to 1 on it.

While the PR was open, three of these tests (all new in it) were changed for the owner's feedback: words on a button
are now checked on `ButtonFill` and `ButtonFillBusy` (and on `ChosenFill`) instead of on `Brand` and `BrandStrong`; the
dark `OnBrand` is slate-50, no longer the deep shade; the list of keys has the five fills.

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
- In charcoal on the dark page, the chosen chip, day, time and face and the done circle stand out by their light grey
  edge more than by their fill: charcoal has no hue, and its deep shade is close to the page (1.1 to 1) and darker than
  an unchosen tile. Readable (the edge is 5.8 to 1 on a tile); quieter than the others.
- A seventh button colour also needs its matt button in `BrandFills` (a missing one falls back to the purple's, and the
  tests over `BrandPalettes.All` would fail on its hue).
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
- Whether the matt buttons are calm enough to the owner's eye: chosen by rule and calculation, looked at in the
  pictures, not yet seen by him on a phone.

## Rollback

Revert the commits. Put back `UserAppTheme = AppTheme.Light` alone to keep the new code but stay light: every page
then wears the light set exactly as before. Nothing is stored; no API change.
