# 0115. Pictures of every app screen, and the app's look

Status: Decided — owner may veto
Date: 2026-12-09
Issue: the owner (2026-12-08) kept .NET MAUI for the client app (ADR 0097) — "we can polish it nicely". Nobody had
looked at its screens: it had only been seen to stay up for 25 seconds on Windows. Then, 2026-12-09: "disable add
another service on maui".

## Context

The app's screens were written by agents against the screen models in `Salon.Mobile.Core`, which have tests; the
pages themselves had none and no picture. There is no emulator and no phone on the build machine, and no Mac. A look
pass needs pictures, made again after every change, without a person tapping through the booking.

## Decision

### A picture run, in Debug builds only

- `Salon.Mobile.exe --shots <folder>` (the Windows target, Debug) opens a 390 x 844 page (the window is grown by its
  frame and title bar until the page itself is that size), books on the demo salon (ADR 0097) and saves a PNG of each
  screen and state, 22 in all, then ends by itself. `--large-text` with it draws every label, button and field 1.3
  times larger, as a phone set to a larger text size does.
- **It drives the screen models and the navigation the pages use** (`ServicesScreen.ChooseServiceAsync`,
  `TimeScreen.PickTimeAsync`, `INavigator` over Shell, ...), never pixel taps, so it walks the real flow and keeps
  working when the look changes. Pages are found as Shell shows them.
- **Always the same pictures**: a fixed clock (Tuesday 12 January 2027, 07:30 London) under the demo, and the first
  service list answered "offline" so the screen that says so is pictured. Each answer takes 900 ms, and the "on its
  way" states are pictured 400 ms after the tap.
- **Captured with MAUI's own `VisualElement.CaptureAsync`**, which works on an unpackaged Windows build, and scaled to
  the phone's 390 width with Windows' own imaging (`Windows.Graphics.Imaging`). No package.
- **A run can never hang**: each wait has 20 s, the whole run 2 minutes on a watchdog thread; an exception anywhere, a
  wait too long or the watchdog writes a line in `shots.log` in the folder and ends the app with exit code 1.
- Everything is under `#if DEBUG` (`src/Mobile/Salon.Mobile/Shots`); a Release build has none of it.
- The chosen set is kept in `docs/mobile/screens/` (README there lists them and says how to make them again). It is
  the app as shipped, with one service a visit. With several services switched on (below) the walk also pictures
  "Add another service" and saves that run into a `several-services` folder inside the one named; that set is not kept.

### Several services in one visit: switched off in the app

- The owner, 2026-12-09: "disable add another service on maui". On the web the feature stays as code behind a
  switch that is off; the app does the same.
- **The app's own switch, `SeveralServices` in `appsettings.json`, false** (`SalonAppOptions.SeveralServices` in
  `Salon.Mobile.Core`). Off, `BookingSession.CanHoldAnotherService` is false whatever the salon answers: the time
  screen shows no "Add another service", `TimeScreen.AddServiceAsync` says the visit cannot hold another and never
  opens the list that adds, and `BookingSession.AddService` refuses a second service. On, the app follows the salon
  (`SalonInfo.SeveralServices`, `MaxServices`) exactly as before.
- **Why in the app as well as on the server**: the app already hides the button when the salon says no, but a salon
  that allows several (the demo salon does) would still be offered it, and an app on a phone cannot be changed the day
  the web's switch changes. Off in the app and off on the web, both have to be switched on to bring it back.
- **The rule lives in the Core**, so it has tests (`SeveralServicesSwitchTests`). The other tests of a visit of several
  services run with the switch on and are unchanged.
- In a Debug build `{ "SeveralServices": true }` in `appsettings.Local.json`, or `--several-services`, turns it on
  (docs/mobile/RUNNING.md). A Release build reads only `appsettings.json`.

### The look, after looking

The web's booking pages (ADR 0080, 0086, 0094, 0105) are the reference; the app follows their palette, corners and
manner, not their every pixel.

- **One type scale**: Title 22 on every page and sheet, Heading 17, names, values and sentences 15, labels 14,
  lengths, hints and captions 13. Before: titles at 20 and 22, names at 14, captions at 12.
- **The web's page**: stone-50 behind everything, white fields and white or slate-100 cards on it.
- **Corners**: 10 on what is pressed or typed into, 14 on cards and day tiles, round for chips and faces.
- **A row books as a whole**, as on the web (`.choice-card`): the "Book" at its right is a small tag, not a
  44-high outlined button beside the row. The row is the 44-plus target.
- **One solid button at the bottom of each step**: Continue (time) and Send code (details) are fixed in a white bar at
  the bottom; the code screen keeps its button right under the field because the keyboard is open there. A button not
  yet allowed is slate-200 with slate-500 words (readable), not white on pale grey or a faded purple.
- **Busy, empty and offline states are seen**: "Loading…" under a ring; offline as a sentence with an icon and a solid
  Try again; a ring inside Send code and Confirm booking while the call is on its way.
- **Errors next to the field**: the field's edge turns red and the sentence is right under it (the phone hint after).
- **Faces**: one `Face` style (72, brand ring) on the staff step and in the time page's sheet, three across; a name
  wraps to two lines instead of widening its column. The time card shows a chosen person's initials, not the
  "anyone" icon (`VisitPartCard.StaffIsPerson`, the one change in `Salon.Mobile.Core`).
- **Windows only**: the TextBox's own box and blue focus line no longer show inside the drawn field, and the
  CheckBox drops WinUI's 120-wide minimum.

## Consequences

- Anyone can see every screen in about 35 seconds on a Windows desk with the MAUI workload, and an agent can look at
  the pictures after a change. Nothing new to install; no new dependency.
- The pictures are Windows pictures (Segoe UI). Android and iOS draw with their own fonts and controls; they have not
  been seen running (no emulator, no phone, no Mac). The Android target compiles.
- `--large-text` stands in for the phone's text size setting; it scales labels, buttons and fields, not text inside
  formatted spans.
- No new words: every word on the new states was already in both languages.

## Not done (for the owner)

- **A service with options shows its first option's description as the group's** ("Colour: Roots only, matched to
  your colour."), and "More" opens it with no Book button. The web shows no description on a group. A test asserts
  the app's behaviour as it is (`ServicesScreenTests`), so it is left for the owner to choose: no description on a
  group (as the web), or each option's own under it.
- **The details card does not say who with**, where the web's does ("With Anyone available"). The screen model has
  no such line; adding it is a small feature, not a look change.
- **The masked number in "We've texted a 6-digit code to •••• ••• 123"** can break across lines at large text sizes;
  non-breaking spaces would change a sentence a test checks. Done in ADR 0127.
- The step count ("Step 2 of 3") the web shows on a phone, and the "Change service" link on the time card.
