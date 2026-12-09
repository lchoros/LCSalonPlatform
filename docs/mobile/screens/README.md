# Pictures of every screen of the client app

Made by the app itself on the demo salon (ADR 0115): a 390 x 844 phone page on Windows, Tuesday 12 January 2027 as
"today", a booking of a ladies' cut with Chloe. Windows draws them (Segoe UI); Android and iOS look alike but use their
own fonts and controls. They show the app as shipped: one service a visit, no "Add another service" (the app's
`SeveralServices` switch is off, ADR 0115). Since ADR 0118 the steps say "Step 1 of 3" to "Step 3 of 3" as the web's
phone pages do, the details summary says who with, and a group's row carries no description.

| Picture | What it shows |
|---|---|
| `01-services-offline.png` | The service list could not be loaded: what happened and Try again |
| `02-services-loading.png` | The list on its way |
| `03-services.png` | The service list: search, filter chips, rows with price, length and Book; no description on the Colour group |
| `04-services-search.png` | "colour" typed in the search |
| `05-services-no-match.png` | A search with no result, and "Show all services" |
| `06-services-options.png` | A service with options (Colour) opened under its row |
| `07-services-description.png` | All of a service's description, with Book at the bottom |
| `08-staff.png` | Who with: "Step 1 of 3", faces, "Anyone available" first, no prices |
| `09-time.png` | The time page with Chloe chosen: her higher price (£45 instead of from £38), "Step 2 of 3" beside the total |
| `10-time-too-early.png` | Continue tapped before a time: "Choose a time first." |
| `11-time-loading.png` | Another day tapped, the answer on its way (the days and times go pale) |
| `12-time-closed-day.png` | A day with no free times |
| `13-time-chosen.png` | A time chosen: the card's own time, the total, Continue ready |
| `14-time-who-with.png` | The time page's own "who with" sheet, only the people free then |
| `15-details.png` | Your details, empty: "Step 3 of 3", and the booking "With Chloe Evans" |
| `16-details-errors.png` | Send code with nothing typed: red edges and the errors under the fields |
| `17-details-filled.png` | Filled in |
| `18-details-filled-end.png` | The bottom of the form: the marketing tick, privacy, changes and cancellation |
| `19-details-sending.png` | Send code tapped: the ring while the code is sent |
| `20-code.png` | The code, empty: Confirm booking grey until six digits are in |
| `21-code-wrong.png` | A wrong code and the attempts left |
| `22-done.png` | Booked |
| `large-text/*.png` | Some of the same screens with every word 1.3 times larger (a phone's larger text setting) |

## Against a real booking API (`live/`)

The same app walking the real `/api/v1/booking` of a local web host in Development, on the seeded demo salon
`studio-20` (Studio 20; its staff and services are made up by the seeder), on 9 December 2026 (ADR 0118). The client's
details are made up too: Jane Smith, an Ofcom drama number, an example.com address. The code was read from Mailpit and
the booking finished.

| Picture | What it shows |
|---|---|
| `live/01-services.png` | 47 rows, 15 of them groups of options, the salon's long names, prices "from" where people charge differently |
| `live/02-services-category.png` | The "Kids" chip: a subcategory of Hair (the API sends only the subcategory's name) |
| `live/03-services-options.png` | A group's options ("Option 1", "Option 2") open under its row |
| `live/04-staff.png` | Who with: five choices, initials (the demo salon has no photos) |
| `live/05-time-no-times.png` | A Sunday: no free times |
| `live/06-time-chosen.png` | A time chosen with Anna Kowalska |
| `live/07-details.png` | The details: "With Anna Kowalska", no "Changes and cancellation" (the salon has no free window and no fee) |
| `live/08-code.png` | The code screen, the number masked by the server |
| `live/09-done.png` | Booked, as the server confirmed it |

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

Add `--several-services` to see the switched-off feature: the walk then also pictures "Add another service" (23
pictures) and saves them into a `several-services` folder inside the one named. Those are not kept here.

The `live/` set comes from `--shots <folder> --live` against a local web host: see `docs/mobile/RUNNING.md`, "Pictures
against your local web host".
