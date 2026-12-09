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
web shades, and nothing else. When the web gets a dark page, the two should be compared and one made to follow the
other.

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
    theme)` gives a salon colour's ten shades for either. `SalonLook` (Core, tested) follows both the salon's answer
    and the phone (`FollowPhone`), and says every colour under its key (`Resources`, 31 keys).
  - `Look/SalonColours.cs` reads `Application.RequestedTheme` at start-up, writes the 31 keys into the application's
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

The six colours themselves are too dark to read on near-black (purple 3.0 to 1, charcoal 1.9), and one value cannot
be both a fill with white words (needs to be dark) and words on the dark page (needs to be light). So on the dark page
each colour **turns its own web shades end for end**, the way Material's dark theme does ("a light colour with dark
words"): buttons, links, rings, the chosen day, time and face take the colour's light `line` shade, with the colour's
`deep` shade as the words on them; `edge` when pressed or busy; the dark `deep` shade becomes the soft wash (a chosen
chip, the letter's circle, the offline and done circles) with the pale `soft` shade as words on it; resting and warmed
edges take the `pale` shade. The one shade not on the web is the misty wash behind a row's options, half way from
`deep` to the page (`BrandPalettes.OnDark`). The light shades are untouched.

So a purple salon's dark app has lavender buttons with dark purple words; a charcoal salon's has light grey buttons with
near-black words. **The owner may prefer the colour itself kept on the buttons with white words**: that needs one more
key (the colour as ink, separate from the colour as a fill) and a deeper shade per colour that passes 3 to 1 against the
page, roughly each colour's `pale` shade; it was not taken because it splits every use of `Brand` in the pages in two.

**Contrast, by calculation, in `tests/Salon.Tests.Mobile/Look/DarkContrastTests.cs`**, every colour in both settings
(WCAG AA: 4.5 to 1 for words, 3 to 1 for edges and large marks). Dark figures:

| Colour | Words on a button / busy | The colour as words on the page / a field / its soft wash / the options' wash | Softer edges on the page / a field / a grey card |
|---|---|---|---|
| purple | 5.68 / 8.36 | 7.93 / 6.09 / 5.68 / 6.98 | 4.09 / 3.14 / 3.62 |
| lavender | 7.10 / 9.83 | 9.31 / 7.15 / 7.10 / 8.35 | 4.07 / 3.13 / 3.61 |
| sage | 7.09 / 9.86 | 9.20 / 7.07 / 7.09 / 8.25 | 4.08 / 3.13 / 3.61 |
| blue | 7.09 / 9.77 | 9.34 / 7.17 / 7.09 / 8.36 | 4.03 / 3.09 / 3.57 |
| rose | 6.99 / 9.76 | 9.09 / 6.98 / 6.99 / 8.17 | 4.06 / 3.12 / 3.59 |
| charcoal | 6.77 / 10.38 | 7.52 / 5.78 / 6.77 / 7.18 | 4.08 / 3.14 / 3.62 |

The same tests check the light setting for the pairs it has always kept (words on a button, the colour as words, the
ring against the page), and the page's own words in both. **Four light pairs fall short and were left as they are**,
since the light look is not this change's to alter: grey words in a grey card (`MutedInk` on `CardFill`, 4.3), the
waiting button (slate-500 on slate-200, 3.9; `Colors.xaml` said 4.8, which is against white, and now says both), the
edges of fields, chips and times (slate-300, 1.4), and the green mark of a free day (2.5). The dark page keeps all four
(a test says so). The light soft edges (`BrandEdge`, 1.7 on white for the purple) are the web's own.

Other tests: `PhoneThemeTests` (a new look is light; dark puts on both dark sets and raises one change; the same
setting again changes nothing and light again is the light exactly; a salon's answer on a dark phone is worn dark and
remembered by name; the 31 keys once each in both settings; the dark shades are the light ones turned round; the light
page's 21 values written out; `Colors.xaml` starts as the light page under every key; no page or style names a colour
key as a `StaticResource` or writes a colour of its own). The two XAML checks failed before the pages were changed.

### Things that were wrong in the first dark pictures

- **The tick in a ticked box** was WinUI's own near-white on the pale purple, 2.3 to 1. On Windows the tick now takes
  `OnBrand` (`Look/WindowsTick.cs`: one brush for every box, recoloured with the rest), dark on the dark page and
  white, as before, on the light one. Android and iOS draw their own ticks; not seen.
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
- In charcoal on the dark page, the chosen chip and the done circle stand out by their edge and tick more than by their
  fill: charcoal has no hue, and its deep shade is close to the page (1.1 to 1). Readable; plainer than the others.

## Not verified

- **Android and iOS running**, in either setting: no emulator, phone or Mac here. The Android target compiles with no
  warnings. Not seen: the switch while the app is open (`RequestedThemeChanged` is MAUI's own event, and the activity
  keeps `ConfigChanges.UiMode` so it is not restarted), the status and navigation bars, Android's and iOS's own ticks
  in a ticked box, and the text cursor and selection handles (Android's `colorAccent`, still purple).
- The splash screen and the app icon stay purple in both settings (ADR 0122).
- **Windows following the desk's own setting** without `--dark` was not tried by switching the desk; the picture runs
  set `UserAppTheme` and so prove the colours, not the following.
- The web's dark page, which does not exist yet.

## Rollback

Revert the commits. Put back `UserAppTheme = AppTheme.Light` alone to keep the new code but stay light: every page
then wears the light set exactly as before. Nothing is stored; no API change.
