# Pictures of every screen of the client app

Made by the app itself on the demo salon (ADR 0115): a 390 x 844 phone page on Windows, Tuesday 12 January 2027 as
"today", a booking of a ladies' cut with Chloe. Windows draws them (Segoe UI); Android and iOS look alike but use their
own fonts and controls. They show the app as shipped: one service a visit, no "Add another service" (the app's
`SeveralServices` switch is off, ADR 0115). Since ADR 0118 the steps say "Step 1 of 3" to "Step 3 of 3" as the web's
phone pages do, the details summary says who with, and a group's row carries no description. Since ADR 0119 the chips
are the web's tiles (top-level categories, a second row of subcategories, counts, pale when empty), a chosen category
lists its subcategories under headings, each row starts with the service's picture or its letter, and a row of options
says the range of its prices and "Options: 3". The demo's two pictures are plain colour fades drawn in code.

| Picture | What it shows |
|---|---|
| `01-services-offline.png` | The service list could not be loaded: what happened and Try again |
| `02-services-loading.png` | The list on its way |
| `03-services.png` | The service list: search, chips with counts, rows with the letter or the picture (the manicure, the brows), price, length and Book; the Colour group "£55.00 – £147.00", "Options: 3" |
| `04-services-category.png` | Hair chosen: the second row "All Hair, Women, Men", Hair's own Colour first, then WOMEN and MEN headings |
| `05-services-subcategory.png` | Women chosen in the second row: its one service, no headings |
| `06-services-search.png` | "blow" typed: every count follows the search; Nails, with nothing, pale |
| `07-services-no-match.png` | A search with no result, and "Show all services" |
| `08-services-options.png` | A service with options (Colour) opened under its row |
| `09-services-description.png` | All of a service's description, its picture larger above it, with Book at the bottom |
| `10-staff.png` | Who with: "Step 1 of 3", faces, "Anyone available" first, no prices |
| `11-time.png` | The time page with Chloe chosen: her higher price (£45 instead of from £38), "Step 2 of 3" beside the total |
| `12-time-too-early.png` | Continue tapped before a time: "Choose a time first." |
| `13-time-loading.png` | Another day tapped, the answer on its way (the days and times go pale) |
| `14-time-closed-day.png` | A day with no free times |
| `15-time-chosen.png` | A time chosen: the card's own time, the total, Continue ready |
| `16-time-who-with.png` | The time page's own "who with" sheet, only the people free then |
| `17-details.png` | Your details, empty: "Step 3 of 3", and the booking "With Chloe Evans" |
| `18-details-errors.png` | Send code with nothing typed: red edges and the errors under the fields |
| `19-details-filled.png` | Filled in |
| `20-details-filled-end.png` | The bottom of the form: the marketing tick, privacy, changes and cancellation |
| `21-details-sending.png` | Send code tapped: the ring while the code is sent |
| `22-code.png` | The code, empty: Confirm booking grey until six digits are in |
| `23-code-wrong.png` | A wrong code and the attempts left |
| `23a-code-again-ready.png` | "Didn't get it?" after its minute: Send again ready (ADR 0172). In `22` and `23` it rests, with a countdown |
| `23b-code-again-sending.png` | Send again pressed: "Sending a new code…" |
| `23c-code-again-sent.png` | Sent: the sentence, what was typed kept, the countdown anew |
| `23d-code-again-last.png` | The hour's last code: the button is gone |
| `24-done.png` | Booked |
| `large-text/*.png` | Some of the same screens with every word 1.3 times larger (a phone's larger text setting) |

## With the code by email (`email/`)

The same walk with the demo salon emailing its codes (`--email-codes`, ADR 0149), as a server does unless text codes are switched on. The set
above texts them.

| Picture | What it shows |
|---|---|
| `email/17-details.png`, `email/20-details-filled-end.png` | "Email" instead of "Email (optional)", and under it where the code will go |
| `email/18-details-errors.png` | The address missing |
| `email/22-code.png`, `dark/email/22-code.png`, `large-text/email/22-code.png` | "Enter the code we emailed you", the address with its middle hidden |

## In a salon's own button colour (`colours/sage/`)

Since ADR 0122 the app wears the colour the salon gave its buttons on the web (`SalonInfo.ButtonColour`). The set above
is the demo salon in the default purple, so it stays comparable from one change to the next. These are the same walk
with the demo salon answering `sage` (`--colour sage`): buttons, chosen chips, the chosen day, time and face, rings,
links and the tick all follow it. The first two pictures of such a run (offline, loading) are still purple: on a first
start nothing is remembered yet and the salon has not answered.

| Picture | What it shows |
|---|---|
| `colours/sage/03-services.png` | The list: the chosen "All" chip, the letters' circles, the Book tags, the More links |
| `colours/sage/04-services-category.png` | Hair and "All Hair" chosen |
| `colours/sage/15-time-chosen.png` | The chosen day and time, Change, Continue |
| `colours/sage/16-time-who-with.png` | The faces' rings and the chosen face |
| `colours/sage/24-done.png` | The tick, Manage this booking, Book another appointment |

## On a phone set to dark (`dark/`)

Since ADR 0127 the app follows the phone's light or dark setting, and changes while it is open when the phone switches.
`dark/` is the same walk on a dark phone (`--dark`): all 28 pictures, named as above. The page is not black but a
deep, quiet purple-slate: the structure of a dark look the owner chose (cards a little lighter, fields, chips and
tiles a step lighter again, thin quiet edges) in the purple's hue at low saturation, with off-white words of the same
faint cast. It is the same for every salon colour. No large area is bright: the purple's buttons are a matt, greyed purple with near-white
words; the chosen day, time, face and chip are one look, a deep purple with a two-wide lavender edge and near-white
words; links, rings, the Book tag, the mark under a day with free times and other small marks are lavender. In both
settings that mark is the salon's colour, not green (ADR 0127); the light set is otherwise unchanged.

| Picture | What it shows |
|---|---|
| `dark/01-services-offline.png` … `dark/24-done.png` | Every screen and state of the list above, dark |
| `dark/19-details-filled.png` | The ticked box (lavender, small) with a deep purple tick on Windows, and the matt Continue now allowed |
| `dark/15-time-chosen.png`, `dark/16-time-who-with.png` | The chosen day, time and face: deep purple with a lavender edge, not a pale block |
| `dark/11-time.png` | Continue waiting (slate, grey words), beside the matt ready Continue of `dark/15-time-chosen.png` |
| `dark/large-text/03-services.png`, `15-time-chosen.png`, `18-details-errors.png`, `22-code.png` | Dark with every word 1.3 times larger |
| `dark/colours/sage/03-services.png`, `15-time-chosen.png`, `16-time-who-with.png`, `24-done.png` | Dark, the demo salon in sage: matt grey-green buttons with near-white words, chosen things deep green with a pale sage edge |
| `dark/colours/charcoal/…` (the same four) | Dark in charcoal, the hard one: mid-grey buttons (3.5 to 1 on the page, so no extra edge was needed); the chosen chip, day, time and face a mid grey, lighter than the tiles, with a light grey edge |

`large-text/22-code.png` above was made again for ADR 0127: the masked number "•••• ••• 123" now stays on one line.

## Against a real booking API (`live/`)

The same app walking the real `/api/v1/booking` of a local web host in Development, on the seeded demo salon
`studio-20` (Studio 20; its staff and services are made up by the seeder), on 9 December 2026 with ADR 0119's API. The
client's details are made up too: Jane Smith, an Ofcom drama number, an example.com address. The code was read from
Mailpit and the booking finished. The seeded salon has no service photos, so every row shows its letter.

| Picture | What it shows |
|---|---|
| `live/01-services.png` | 47 rows, 15 of them groups; chips All 47, Hair 26, Brows 6, Eyelashes, ...; "£9.00 – £11.00", "Options: 2" |
| `live/02-services-category.png` | Hair chosen: "All Hair 26, Kids 3, Men 4, Women 19", the KIDS and MEN headings (Hair holds no service itself) |
| `live/03-services-subcategory.png` | Kids chosen in the second row: its three rows |
| `live/04-services-options.png` | A group's options ("Option 1", "Option 2") open under its row |
| `live/05-staff.png` | Who with: five choices, initials (the demo salon has no photos) |
| `live/06-time-no-times.png` | A day with no free times |
| `live/07-time-chosen.png` | A time chosen with Anna Kowalska |
| `live/08-details.png` | The details: "With Anna Kowalska", no "Changes and cancellation" (the salon has no free window and no fee) |
| `live/09-code.png` | The code screen, the number masked by the server |
| `live/10-done.png` | Booked, as the server confirmed it |

## Making them again

On Windows with the .NET 10 SDK and the `maui-windows` workload, from the repository root:

```
dotnet build src/Mobile/Salon.Mobile/Salon.Mobile.csproj -f net10.0-windows10.0.19041.0
src\Mobile\Salon.Mobile\bin\Debug\net10.0-windows10.0.19041.0\win-x64\Salon.Mobile.exe --shots shots
src\Mobile\Salon.Mobile\bin\Debug\net10.0-windows10.0.19041.0\win-x64\Salon.Mobile.exe --shots shots-large --large-text
```

A window opens, walks the booking by itself for about 35 seconds and closes. The pictures and `shots.log` are in the
folder named. Exit code 0 means every picture was saved; 1 means something failed or took too long, and the last line
of `shots.log` says what. Copy the ones you want over these. Debug builds only.

Add `--several-services` to see the switched-off feature: the walk then also pictures "Add another service" (29
pictures) and saves them into a `several-services` folder inside the one named. Those are not kept here.

Add `--colour <name>` (`lavender`, `sage`, `blue`, `rose`, `charcoal`) to have the demo salon answer with that button
colour; the `colours/sage/` set is five pictures of `--shots shots-sage --colour sage`. A picture run never remembers a
colour, so a run without `--colour` is always the purple.

A run is always light, whatever the desk is set to. Add `--dark` for the phone set to dark (ADR 0127); it combines with
`--large-text`, `--colour <name>` and `--live`. The `dark/` set is `--shots shots-dark --dark`; `dark/large-text/` is
four of `--dark --large-text`; `dark/colours/<name>/` four of `--dark --colour <name>`.

The `live/` set comes from `--shots <folder> --live` against a local web host: see `docs/mobile/RUNNING.md`, "Pictures
against your local web host".
