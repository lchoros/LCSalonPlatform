# 0118. The app as the web says it, and a picture run against the real booking API

Status: Decided — owner may veto (the three parity choices were made by the Orchestrator)
Date: 2026-12-09
Issue: ADR 0115 left three gaps between the client app (ADR 0097) and the web's phone booking pages, and the app had
never been run against the real `/api/v1/booking`.

## Context

The web's phone pages (ADR 0094, 0104, 0105) are the reference for the app's booking. ADR 0115 listed what the app
still said differently: the details card did not say who with, there was no step count, and a service with options
showed its first option's description as the group's. Every picture so far was of the demo salon in
`Salon.Mobile.Core/Demo`, which answers what the app expects; a real salon's answers had never been seen on the app's
screens. There is still no emulator, phone or Mac on the build machine.

## Decision

### 1. Who with, in the details summary

- Under the visit and the time, a line as the web's summary has it (`Details.cshtml`, `summary-staff`): "With" and the
  person's name, or "Anyone available" where nobody is named (the words are the web's: `Booking.Public.Done.Staff`,
  `Booking.Public.Anyone`).
- **The web's rule for several services** (`BookingSummaryHandler`): one name when one person does it all; otherwise
  each in the order of the services, "Anyone available" for each with nobody named. The app keeps one service a visit
  (ADR 0115), but the rule costs nothing and stays right if the switch is turned on.
- The name comes from the last availability answer the details book (`VisitPartItem.StaffId` among its `Staff`); the
  contract did not change. `DetailsScreen.StaffText`, with the label `Details.Staff` ("With" / "Z kim").
- A service only one person offers: the server answers `StaffId` null and `Anyone` true (`VisitLineReader`), and the
  web's details then say "Anyone available" too; the app says the same.

### 2. The step count

- The web shows a step on a phone only on three pages, counted from the staff step because the service is behind
  the client already (ADR 0094, 0104): **"Step 1 of 3"** on who with, **"Step 2 of 3"** on the time (in the fixed foot,
  beside the total), **"Step 3 of 3"** on the details. The service list and the code page carry none. The time page
  says "2 of 3" even when the staff step was skipped.
- The app mirrors it exactly: the same three screens, the same places (small words over the title on who with and the
  details; above "Total" in the time page's foot), none on the list, the code or done. `BookingSteps` in the Core holds
  the numbers; `Common.Step` is "Step {0} of {1}" / "Krok {0} z {1}", the web's own words.

### 3. No description on a group's row

- The web's list shows a group's title, its count and prices, and no description; its options show none either. The
  app's group row showed the first option's description that had one ("Colour: Roots only, matched to your colour."),
  and "More" opened it in a sheet with no Book button.
- **Now no description on a group's row**; each option keeps its own `Description` in the Core (`ServiceOption`), as
  the web keeps it on the service; the page does not show it under an option, as the web does not.
- `ServicesScreenTests.Rows_show_name_description_price_with_from_and_duration_and_options_share_one_row` asserted the
  old behaviour (`gel.Description.ShouldBe("Long-lasting colour.")`). It now asserts the decided one: the group's
  `Description` is null and the options keep theirs. A decided change of behaviour, not a weaker test.

### 4. A live picture run

- `Salon.Mobile.exe --shots <folder> --live` (Debug, Windows) walks the salon at `BaseAddress` (the git-ignored
  `appsettings.Local.json`) over HTTP instead of the demo, through the same screen models as the demo walk
  (`ShotWalk.RunLiveAsync`). It pictures what the real answers hold and goes as far as they let it: the list, its
  categories, a group, a description if any, the staff step if any, a day with no times if any, a time, the details,
  the code and done. Where an answer stops the booking it pictures that screen and writes why in `shots.log`.
- **The code** is read by the walk, not by the app: from Mailpit's API on the desk, or from the host's log
  (`--sms-log`, the `LogSmsProvider` line). Both live in `Shots/`, which a Release build does not compile. Without
  either the walk stops at the code screen.
- **The client is made up**: Jane Smith, a random number from Ofcom's drama range (07700 900000 to 900999), an
  example.com address; the salon is the seeded `studio-20`. A few pictures are kept in `docs/mobile/screens/live/`.

### 5. What the live run showed, and the fix

Run on 2026-12-09 against a Development host from this branch on its own empty database (`salon_dev_maui`, migrated
and seeded at start), it booked "HAIR KIDS 22: Girl's Haircut" with Anna Kowalska and reached the done screen.

- **Fixed in the app**: the seeded salon has no free change window and no fees (`FreeChangeHours` 0). The details
  said "Changes and cancellation: Free up to 0 hours before the visit." The app now follows the web's rules
  (`Details.cshtml`): the window only when there is one, the late fee only after it, the no-show fee when there is one,
  and no section at all otherwise.
- **Seen and right**: 47 rows from the salon's long names, 15 groups whose options are "Option 1" / "Option 2", prices
  "from" where people charge differently, durations of a group shown once when its options are equally long, initials
  where there are no photos (the seeded salon has none), a closed Sunday, the masked number on the code screen.
- **Not the app's to fix** (the API and the contract are the owner's; reported, not changed): the list sends a
  subcategory's own name as `CategoryName` ("Kids" for the services filed under Hair > Kids) and nothing about its
  parent, so the app's chips read Kids, Men, Women, Brows, ... where the web offers Hair and then its subcategories
  (ADR 0110). `ServiceItem` has no picture of a service, so the web's photo-or-letter beside each row cannot be shown.
- **The host, not the app**: with Mailpit not running, `POST /api/v1/booking/start` answers 500: `LogSmsProvider`
  mirrors the text by SMTP, the connection to port 1025 is refused, and the whole start (the code included) rolls
  back. The web booking fails the same way. RUNNING.md now says to start Mailpit first.

## Consequences

- The app says who with and which step, as the web does, in both languages; three words more (`Common.Step`,
  `Details.Staff`), checked by the tests that read every key.
- Anyone with a local host can see the app on real data in about 20 seconds, and an agent can look at the pictures.
- A live run makes a real booking on the database it points at; use a database of its own (RUNNING.md).
- Still not seen: Android and iOS running (no emulator, phone or Mac); the Android target compiles.

## Not done (for the owner)

- The group row's price on the web is a range ("£9.00 – £11.00") and its second line the count of options; the app says
  "from £9.00" and "Options: Option 1, Option 2".
- The "Change service" link on the time card, and the categories-then-subcategories filter, which needs the parent
  category in the API's list (above).
