# 0122. The app wears the salon's button colour, and a code that could not be sent

Status: Decided — owner may veto (Tier 2: it adds a field to the `/api/v1/booking` contract; the owner approves the PR)
Date: 2026-12-09
Issue: ADR 0105 lets a salon's owner pick the colour of its buttons on the web, but the client app is built for one
salon and always wore the purple, so a client of a salon with sage buttons saw a different product in the app. And
another branch makes `POST /start` answer 503 when the text provider fails; the app had to be shown to cope.

## Context

The web puts the salon's `LookSettings.ButtonColour` on `<html data-accent>` and swaps nine `--color-brand-*` shades per
colour (`Styles/app.css`). The app had one copy of the purple in `Resources/Styles/Colors.xaml`, read by every style
and page as `{StaticResource ...}`, which is read once when a page is built. Nothing in the API said the colour.

## Decision

### The contract: one optional field at the end of `SalonInfo`

```json
{"name":"Studio 20","culture":"en-GB","currency":"GBP","timeZoneId":"Europe/London","severalServices":false,
 "maxServices":1,"buttonColour":"sage"}
```

- **The name, not the shades** (`ButtonColour`, `buttonColour`): one of `purple`, `lavender`, `sage`, `blue`, `rose`,
  `charcoal`. The contract stays small, and a colour the app does not know (a later seventh) falls back to the purple.
- **Always sent, `purple` included**, for a salon that never chose: the value the layout puts on `data-accent`
  (`ButtonColours.Normalize`, so a saved value no longer on offer is `purple` too). Null only from an older server.
  Sending the purple rather than null keeps "older server" and "never chose" apart, at no cost.
- Read in `BookableServicesHandler` with `ISettingService.LoadAsync<LookSettings>()`, which is cached per tenant
  (the cache key carries the tenant id), as the layout reads it: no query of its own on a warm cache.
- One existing assertion changed by decision, not weakened: `Services_are_the_salons_active_ones_...` now expects
  `new SalonInfo(..., false, 1, "purple")`. New tests: the six old fields then `buttonColour` last; each salon says its
  own colour and a second salon's choice (and its change) never shows in the first's answer; a saved colour no longer
  offered is `purple`. They failed before the handler sent the colour.
- Older apps skip the field (System.Text.Json ignores unknown properties) and wear the purple they were built with. A
  new app against an older server reads null and wears the purple.

### The app

- **The palettes are the app's own copy** (`Salon.Mobile.Core/Look/BrandPalettes.cs`), copied from the web's
  `[data-accent]` blocks with the source named in the file: Brand, BrandStrong (pressed and busy), BrandBright,
  BrandDeep (words on the soft wash), BrandLine, BrandEdge, BrandSoft (the pale tint), BrandMist, BrandPale, and
  OnBrand (words on the primary; white for all six).
- **A seventh colour needs both places**: `ButtonColours.All` and a `[data-accent]` block on the web, and a palette in
  the app. The mobile Core must never reference the web, so the six names are asserted by hand
  (`BrandPalettesTests`). Beyond the brief, the same test reads the web's `app.css` **as a text file** (as
  `PageWordsTests` reads the pages) and fails when a block and a palette differ in a name or a shade, so the two copies
  cannot drift unseen. A colour added on the web without one in the app fails that test, not the app.
- **Every brand colour is a `{DynamicResource ...}`**: in `Styles.xaml` (buttons, outlined and link buttons, the Book
  tag, the tick box, both spinners, the letter's circle, the faces' ring, links, Shell) and in every page (chosen chips
  and their counts, the chosen day and time, the chosen face, the options' wash and chevron, the arrows, the offline
  circles, the done tick, the busy button's pressed shade). White on a brand fill became `OnBrand`. A test fails on any
  `{StaticResource Brand...}` left in the app's XAML, and checks `Colors.xaml` starts as the purple palette under every
  key the salon's colour replaces. The unused `BrandBrush` resource was removed (it would have stayed purple).
- **`SalonLook` (Core) decides, `SalonColours` (app) applies.** `BookingSession.SetServices` raises `SalonChanged`;
  `SalonLook` turns the salon's name into a palette and raises `Changed` only when it differs. `SalonColours.Wear`
  writes the ten shades over the same keys in `Application.Resources` at start-up and on every change, on the UI
  thread, so pages already built follow at once.
- **Before the salon answers**: the colour remembered from the last start, else the purple. **Remembered** in MAUI's own
  `Preferences` (no new package; the colour's name only, nothing about the client), written whenever the salon answers.
  So a phone does not flash purple on every start; a first start, or a salon that has since changed colour, shows the
  old colour until the service list answers (the first screen), then the new one. Remembering was cheap: one key, two
  calls, and a failure to read or write it means the purple, never a stopped booking.
- **No answer (offline)** keeps whatever is worn. An older server (null) or an unknown name wears the purple and
  remembers it.
- **Contrast (WCAG AA, 4.5 to 1)** is tested in the Core for all six (`ContrastTests`): OnBrand on Brand and on
  BrandStrong; Brand on the page (stone-50), on a card (slate-100), on white, on BrandSoft and on BrandMist; BrandDeep on
  BrandSoft; BrandPale on the page. Words on a button (OnBrand on Brand) / on a busy button: purple 6.50 / 8.36, lavender
  5.77 / 7.63, sage 5.92 / 7.86, blue 5.68 / 7.54, rose 5.86 / 7.74, charcoal 10.42 / 12.48. The lowest pair of each:
  BrandPale on the page for purple 4.63, lavender 4.64, sage 4.64, rose 4.66 and charcoal 4.63; Brand on BrandSoft for
  blue 4.68.
- **Pictures**: the kept default set stays in the purple. `--shots <folder> --colour sage` has the demo salon answer
  sage; five of those pictures are kept in `docs/mobile/screens/colours/sage/`. A picture run never remembers a
  colour (`ColourMemoryForThisRun`), so a run in sage leaves nothing for the next run. The default set made after this
  change is byte-identical to the kept one in 19 of 24 pictures; the other five (the loading ring and the details
  screens) differ only in a spinner frame or a caret, and were not replaced.

### A code that could not be sent (503, or a bare 500/503)

- Read first: `BookingApiClient` turns any non-success into `Refused` with the body's `ApiProblem`, or, without a
  readable one (empty, HTML, ASP.NET's own problem details), a problem named by its status (`unexpected` for 5xx) with
  no sentence. `DetailsScreen.OnRefusedAsync` kept the form, set a message, and left Send code free, for every case.
- **What did not hold**: a 503 with `tooManyCodes` and no sentence fell into the 429 branch and said "We have already
  sent several codes to this number. Please wait an hour and try again." A provider failing is not the number's limit.
  Fixed: any 5xx shows the server's sentence when there is one, else the app's own `Common.Unexpected` ("Something went
  wrong. Please try again."), before the 429 rule is asked. No new code in the contract, no new words.
- `CodeNotSentTests` drives the real `BookingApiClient` over a fake host into the details screen: a 503 with
  `Retry-After: 30` and the server's sentence; a bare 503; a bare 500; a 503 with an HTML page; a 500 with ASP.NET's
  problem details; a 503 `tooManyCodes` without a sentence; a bare 429 (still "wait an hour"). Each checks the typed
  details, the tick and the chosen time are kept, no field is marked, the screen is not busy, Send code can run, and
  the next press sends the same request and goes to the code screen. Only the 503-without-a-sentence test failed before
  the fix. `Retry-After` is not acted on: the client may press again at once, and the server decides.

## Consequences

- A salon's app and its web pages wear the same colour; the owner's one choice on the web covers both.
- Not followed by the salon's colour, on purpose or for now: the app icon and the splash screen (set when the app is
  built; a salon's own build may set them), Android's `colorPrimary`/`colorAccent` (the text cursor and selection
  handles), the status of a day with free times (green) and errors (red), which are not the brand on the web either.
- Not seen: Android and iOS running (no emulator, phone or Mac here); the Android target compiles. On Android, colours
  given as dynamic resources to `Stroke` (a brush) rely on MAUI's colour-to-brush conversion, which Windows shows works.

## Rollback

Revert the app commits to wear the purple always; the API's field can stay (older apps ignore it) or be reverted with
the handler, the mapper and its tests. Nothing stored changes. The remembered colour is one `Preferences` key
(`salon.buttonColour`) that is then never read.
