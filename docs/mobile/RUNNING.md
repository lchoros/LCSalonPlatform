# Running the client booking app

Decision record: ADR 0097 (the app), ADR 0104 (the staff step). The app is `src/Mobile/Salon.Mobile` (the screens,
.NET MAUI) over `src/Mobile/Salon.Mobile.Core` (the API client and the state of each screen, plain .NET). It is not in
`Salon.slnx`; open or build `src/Mobile/Salon.Mobile.slnx`.

The flow: Services → Staff (skipped where one person or nobody offers the service) → Time → Your details → Code → Done.

## What you need

- The .NET 10 SDK with the `maui-windows` and `android` workloads (`dotnet workload list`). iOS needs a Mac.
- For Android: the Android SDK and a JDK 17. Visual Studio's installer puts them under
  `C:\Program Files (x86)\Android\android-sdk` and `C:\Program Files (x86)\Android\openjdk\jdk-17.*`. Machine paths
  never go in the project: pass them on the command line (below) or put them in a git-ignored
  `src/Mobile/Salon.Mobile/Salon.Mobile.csproj.user`.

## Which salon the app talks to

The app is built for one salon. Its address is in `src/Mobile/Salon.Mobile/appsettings.json` (`BaseAddress`, the
salon's own host; the API answers under `/api/v1/booking` on it). In **Debug** builds only, a git-ignored
`src/Mobile/Salon.Mobile/appsettings.Local.json` next to it overrides it. The file is read when the app is **built**
(it is embedded), so rebuild after changing it.

| You want | `appsettings.Local.json` |
|---|---|
| The demo salon, no server at all | `{ "Demo": true }` |
| Your local web host | `{ "BaseAddress": "http://studio-20.localhost:5227" }` |

In a Debug build the demo can also be switched on without the file: start the app with `--demo`, or set
`SALON_DEMO=1` in its environment.

## Several services in one visit: switched off

The owner switched it off on 2026-12-09, as on the web, where several services are kept as a disabled feature
(ADR 0115). `appsettings.json` has `"SeveralServices": false`: the app offers one service a visit whatever the salon
answers. The time screen shows no "Add another service", the list that adds cannot be reached, and a second service
is refused (`BookingSession.CanHoldAnotherService`, `SalonAppOptions.SeveralServices`). The code stays.

To see it in a **Debug** build, put `{ "SeveralServices": true }` in `appsettings.Local.json` (with `"Demo": true` for
the demo salon, whose answer allows three) and rebuild, or start the app with `--several-services`. The app then follows
the salon as before: the button shows only when the salon's own answer allows several services. A Release build reads
only `appsettings.json`.

## The salon's colour

The app wears the colour the salon's owner gave its buttons on the web (Settings › Button colour, ADR 0105), as the
salon's `/book` pages do (ADR 0122). It comes in the service list's answer (`SalonInfo.ButtonColour`) and is
remembered on the phone (MAUI `Preferences`, the colour's name only), so the next start wears it from the first screen.
A first start wears the purple until the salon answers. The demo salon answers `purple`. The app icon, the splash
screen and Android's own text cursor are set when the app is built and stay purple.

## Light or dark

The app follows the phone's own light or dark setting, and changes while it is open when the phone switches (ADR
0127). There is no switch in the app. The dark page is a deep, quiet purple-slate, not black, with off-white
words of the same faint cast; on it the salon's colour is a matt button with near-white words, chosen days, times, faces and chips
are a deep tone of it with a light edge, and links and rings are
its light tint. On Android the status and navigation bars take the page's colour. The
Windows build should follow the desk's own setting the same way (not tried by switching the desk); to see the dark page
on a light desk, use a picture run with `--dark` (below).

## Demo mode (no server)

The demo salon (`Salon.Mobile.Core/Demo/DemoBookingApi.cs`) answers every call from memory: Studio Lumen in London,
four people, seven services, Sundays closed. Things to try:

- **The chips**: Hair holds the colour options itself and two subcategories, Women and Men (ADR 0119); choosing Hair
  adds the second row and lists Women and Men under headings. Every chip counts what it holds under the search.
- **Pictures**: the gel manicure and the brows have one (a plain colour fade drawn in code); the rest show a letter.

- **Ladies' cut and blow-dry** or **Gel manicure**: the staff step asks who with, as faces; Chloe charges more, which
  the time screen says once she is chosen (the staff step names no price, ADR 0104 amended).
- **Brow shape and tint**: only Daniel does it, so the staff step is skipped and the time screen comes straight away.
- The code is always **123456**; any other costs one of five attempts.
- **Codes by email**: start a Debug build with `--email-codes` and the demo salon emails its codes, as a server with text
  codes off does (ADR 0149): the address is required and the code screen names it. Works with `--shots` too.
- **Send again** on the code screen is ready after a minute, and twice at most (three codes an hour, as on the server).
- Nothing is kept after the app closes.

## Against your local web host

1. Start the web host as usual: `dotnet watch --project src/Presentation/Salon.Web` (it listens on
   `http://localhost:5227` and seeds the demo salon `studio-20` in Development).
2. Check it in a browser on the desk: `http://studio-20.localhost:5227/book` should show the price list.
3. Put `{ "BaseAddress": "http://studio-20.localhost:5227" }` in `src/Mobile/Salon.Mobile/appsettings.Local.json`.
4. Build and start the app (Windows or Android, below).

The web host finds the salon by the host name (`studio-20.localhost`). A Debug build of the app reaches any address
under `localhost` through `Configuration/LocalHostHandler.cs`: it connects to the desk's loopback (`127.0.0.1` on
Windows, `10.0.2.2` from the Android emulator) and sends `studio-20.localhost:5227` as the Host header, so the salon
is found as it is from the desk's browser. Release builds never do this.

The code text goes to the log (`LogSmsProvider`) and to Mailpit (`http://localhost:8025`), as for the web booking.
**Start Mailpit first**: without it the host's text mirror cannot reach SMTP on port 1025, the code is never saved and
Send code ends in "Something went wrong" (the web booking fails the same way; ADR 0118).

### On a database of its own

To leave your own dev database alone, point the host at an empty one; Development migrates it and seeds `studio-20`
when it starts (`Database:MigrateOnStartup` and `Database:SeedDemo` in `appsettings.Development.json`):

```
ConnectionStrings__Default="Host=localhost;Port=5433;Database=salon_dev_maui;Username=postgres;Password=<yours>" \
ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS=http://localhost:5227 \
dotnet run --no-launch-profile --project src/Presentation/Salon.Web > host.log 2>&1
```

## Windows

```
dotnet build src/Mobile/Salon.Mobile/Salon.Mobile.csproj -f net10.0-windows10.0.19041.0
src\Mobile\Salon.Mobile\bin\Debug\net10.0-windows10.0.19041.0\win-x64\Salon.Mobile.exe
src\Mobile\Salon.Mobile\bin\Debug\net10.0-windows10.0.19041.0\win-x64\Salon.Mobile.exe --demo
```

Or `dotnet run --project src/Mobile/Salon.Mobile/Salon.Mobile.csproj -f net10.0-windows10.0.19041.0`. The Windows
build is unpackaged and is for looking at the screens on a desk. If it closes as soon as it opens, the reason is in
`%TEMP%\salon-mobile-crash.txt`.

## Pictures of every screen

A Debug build on Windows can walk the whole booking by itself on the demo salon and save a picture of every screen
and state (ADR 0115):

```
src\Mobile\Salon.Mobile\bin\Debug\net10.0-windows10.0.19041.0\win-x64\Salon.Mobile.exe --shots shots
src\Mobile\Salon.Mobile\bin\Debug\net10.0-windows10.0.19041.0\win-x64\Salon.Mobile.exe --shots shots-large --large-text
```

It opens a 390 x 844 phone page, books through the same screen models the pages use (no taps on pixels), saves 28
PNGs and `shots.log` into the folder and closes itself, in about 35 seconds. Exit code 1 and a last line in
`shots.log` mean something threw or took too long; it never hangs (20 s a step, 2 minutes a run). `--large-text`
draws every word 1.3 times larger; `--large-text 1.5` (or another factor up to 3) that much larger (ADR 0134). With several services switched on (`--several-services` or the local file) it also
pictures "Add another service" and saves into a `several-services` folder inside the one named. `--colour sage` (or
`lavender`, `blue`, `rose`, `charcoal`) has the demo salon answer with that button colour (ADR 0122). A run is always
light, whatever the desk is set to; `--dark` pictures the phone set to dark (ADR 0127), and combines with the others:

```
src\Mobile\Salon.Mobile\bin\Debug\net10.0-windows10.0.19041.0\win-x64\Salon.Mobile.exe --shots shots-dark --dark
src\Mobile\Salon.Mobile\bin\Debug\net10.0-windows10.0.19041.0\win-x64\Salon.Mobile.exe --shots shots-dark-charcoal --dark --colour charcoal --large-text
```

The kept set, and what each picture shows, is in `docs/mobile/screens/`.

### Pictures against your local web host (`--live`)

`--live` with `--shots` walks the salon at the app's `BaseAddress` instead of the demo (ADR 0118): the web host and
Mailpit running as above, `{ "BaseAddress": "http://studio-20.localhost:5227" }` in `appsettings.Local.json`, a
Debug build made after the file was written, then:

```
src\Mobile\Salon.Mobile\bin\Debug\net10.0-windows10.0.19041.0\win-x64\Salon.Mobile.exe --shots shots-live --live --sms-log host.log
```

Add `--dark` for the same walk on the dark page.

It pictures what the real answers hold, as far as they go: the list, its end, up to four category chips (and, for the
first with subcategories, its first subcategory alone), the first group opened, a description if any service has one, the staff step where the first single service has one (it
chooses the first person), the time page, a day with no times if the window has one, a time, the details (with a
made-up client: Jane Smith, a random Ofcom drama number 07700 900xxx, jane.smith@example.com), the code, and done.
The texted code is read from Mailpit's API (`http://localhost:8025`) or, failing that, from the host's log named by
`--sms-log` (the `SMS to +44...: ... your code is 123456` line `LogSmsProvider` writes); with neither the walk stops
at the code screen and says so in `shots.log`. Wherever the salon's answer stops the booking (offline, no free time,
the details refused) it pictures that screen, writes why in `shots.log` and ends with exit code 0. A run makes a real
booking on that database, and up to 4 minutes are allowed. A Release build has none of this.

## Android (emulator)

Start an emulator first (Android Studio's Device Manager, or `emulator -avd <name>` from the SDK's `emulator`
folder), then:

```
dotnet build src/Mobile/Salon.Mobile/Salon.Mobile.csproj -f net10.0-android -t:Run ^
  -p:AndroidSdkDirectory="C:\Program Files (x86)\Android\android-sdk" ^
  -p:JavaSdkDirectory="C:\Program Files (x86)\Android\openjdk\jdk-17.0.14"
```

`-t:Run` installs the app on the running emulator and starts it; leave it out to only build. For the demo on
Android use `{ "Demo": true }` in `appsettings.Local.json` (there is no command line to pass `--demo` to).

A phone on the same network cannot use `studio-20.localhost`: test a real phone against a salon's real https host
instead.

## Tests

```
dotnet test tests/Salon.Tests.Mobile
```

The screen models, the API client, the words in both languages, every word key the pages name, and whole bookings
through the demo salon. They need no MAUI workload (the project is in Salon.slnx).

## Known limits

- Staff and service photos and the "Manage this booking" link are addresses on the salon's host; against a local host they point
  at `studio-20.localhost`, which the Android emulator's image loader and browser cannot reach.