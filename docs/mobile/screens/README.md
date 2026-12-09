# Pictures of every screen of the client app

Made by the app itself on the demo salon (ADR 0115): a 390 x 844 phone page on Windows, Tuesday 12 January 2027 as
"today", a booking of a ladies' cut with Chloe. Windows draws them (Segoe UI); Android and iOS look alike but use their
own fonts and controls. They show the app as shipped: one service a visit, no "Add another service" (the app's
`SeveralServices` switch is off, ADR 0115).

| Picture | What it shows |
|---|---|
| `01-services-offline.png` | The service list could not be loaded: what happened and Try again |
| `02-services-loading.png` | The list on its way |
| `03-services.png` | The service list: search, filter chips, rows with price, length and Book |
| `04-services-search.png` | "colour" typed in the search |
| `05-services-no-match.png` | A search with no result, and "Show all services" |
| `06-services-options.png` | A service with options (Colour) opened under its row |
| `07-services-description.png` | All of a service's description, with Book at the bottom |
| `08-staff.png` | Who with: faces, "Anyone available" first, no prices |
| `09-time.png` | The time page with Chloe chosen: her higher price (£45 instead of from £38) |
| `10-time-too-early.png` | Continue tapped before a time: "Choose a time first." |
| `11-time-loading.png` | Another day tapped, the answer on its way (the days and times go pale) |
| `12-time-closed-day.png` | A day with no free times |
| `13-time-chosen.png` | A time chosen: the card's own time, the total, Continue ready |
| `14-time-who-with.png` | The time page's own "who with" sheet, only the people free then |
| `15-details.png` | Your details, empty |
| `16-details-errors.png` | Send code with nothing typed: red edges and the errors under the fields |
| `17-details-filled.png` | Filled in |
| `18-details-filled-end.png` | The bottom of the form: the marketing tick, privacy, changes and cancellation |
| `19-details-sending.png` | Send code tapped: the ring while the code is sent |
| `20-code.png` | The code, empty: Confirm booking grey until six digits are in |
| `21-code-wrong.png` | A wrong code and the attempts left |
| `22-done.png` | Booked |
| `large-text/*.png` | The same screens with every word 1.3 times larger (a phone's larger text setting) |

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
