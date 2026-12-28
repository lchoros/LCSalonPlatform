# The booking API for the client app (`/api/v1/booking`)

Decision record: ADR 0097. The shapes are the records in `src/Libraries/Salon.Api.Contracts/Booking/BookingContracts.cs`;
this page says how they are used. Three lanes build against it at once: the API in `Salon.Web`, the app's logic in
`Salon.Mobile.Core`, and the MAUI app.

## Ground rules

- **The salon is the host**, as on the web: `https://{salon host}/api/v1/booking/...`. No tenant id in any address or
  body. The bare platform domain answers 404.
- **Anonymous.** These are the same things the public web pages do; nothing here needs a sign-in. The per-address rate
  limits of the web flow apply to `start`, `verify` and `again` (429 with `ApiProblem`).
- **JSON**, camelCase, `application/json`. Dates `yyyy-MM-dd` and clock times `HH:mm` are in the salon's zone; instants
  are ISO-8601 UTC. The app never converts with the phone's zone.
- **The server decides**, the app shows. Prices, durations, who is free, whether Continue is allowed: all come back in
  the answers. The app holds only what the client chose (`VisitPartRequest` list, the day, the tapped time).
- **Refusals** are `ApiProblem` with status 400 (`validation`), 404 (`notFound`), 409 (`slotTaken`), 429 (`tooManyCodes`).
- **A code that could not be sent**: `start` and `again` may answer 503 with `Retry-After` and `tooManyCodes` with a sentence
  ("We could not send your code just now. Please try again in a moment."). The app reads every 5xx, with or without
  a body of ours, as "not just now": the form keeps everything typed, the server's sentence (or the app's own "Something
  went wrong. Please try again.") shows over it, and Send code can be pressed again. A 5xx is never read as the 429's
  hourly limit (ADR 0122).
- Nothing personal is logged; phone and email never appear in an address.

## Endpoints

| Method and path | Body | Answer | What the web equivalent is |
|---|---|---|---|
| `GET /services` | — | `ServiceList` | `/book` (all services, no paging; the app filters and searches on the phone) |
| `POST /availability` | `AvailabilityRequest` | `Availability` | `/book/{service}?staff=&also=&with=&date=&from=&start=` |
| `GET /terms` | — | `BookingTerms` | the notices on the details page |
| `POST /start` | `StartBookingRequest` | `StartBookingResponse` | the details form's POST |
| `POST /verify/{verificationId}` | `VerifyRequest` | `VerifyResponse` | the code form's POST |
| `POST /verify/{verificationId}/again` | `SendAgainRequest` (`{}`) | `SendAgainResponse` | "Send again" on the code page (ADR 0172) |
| `GET /visits/{appointmentId}` | — | `BookedVisit` | `/book/done/{id}` |

## The flow in the app

1. **Services.** `GET /services` once. Put on the salon's `buttonColour` (see "The salon" below). Show the list (name, description, price with "from", duration under the price,
   the picture or the letter), a search box and filter chips: All, Popular (when any `isPopular`), then the top-level
   categories; a category with subcategories adds a second row ("All Hair", then each subcategory). Options of one
   service (`variantGroup`) sit under one row that opens. See "The service list" below.
2. **Time.** `POST /availability` with one part and no staff. Show the month, the days (`hasTimes` false = struck
   through), Morning / Afternoon / Evening, the times, a card per part (name, price, its own time, "Staff: … [Choose]"),
   the total, and Continue (grey until `canContinue`). Every tap — a day, an arrow (`earlierFrom` / `laterFrom`), a
   time, a person — is the same call again with the new choice; the answer replaces the screen's state.
   A part with `needsStaffChoice` shows "Not chosen yet · Required". Its staff sheet lists `staff` (already narrowed to
   who is free at the chosen time) plus "Anyone available".
3. **Add another service** when `canAddService`: back to the service list in "add" mode (what is already in the visit
   is not offered), then availability again with the longer list of parts, the day and time kept.
4. **Details.** `GET /terms`, then the form: first name, last name, mobile number, email (optional, but required where
   `codeSentBy` is `email`: the code goes there), the marketing
   tick with `consentWording`, a link to `privacyUrl`. `POST /start`.
5. **Code.** When `verificationId` comes back, say where the code went by `codeSentBy` (`sms` with `maskedPhone`, `email`
   with `maskedEmail`; it may differ from the terms, ADR 0149; neither: "We've sent you a 6-digit code"): six digits, `POST /verify/{id}`. `wrongCode` shows `attemptsLeft`;
   `slotTaken`, `expired`, `tooManyAttempts` lead back to the time screen (`expired` only where there is no "Send
   again"). See "Another code" below.
6. **Done.** `GET /visits/{id}`: what was booked, when, who with, and "Manage this booking" opening `manageUrl` in the
   browser.

## Another code (`SendAgainResponse`)

`POST /start` answers with `waitSeconds`: how long "Send again" rests. Null or missing (an older server): the app does not
offer it. A press answers 200 with what came of it, and the app keeps what was typed:

| `outcome` | Meaning | The app |
|---|---|---|
| `sent` | Another code is on its way; the earlier ones work until they run out | Says so, rests for `waitSeconds` |
| `tooSoon` | Nothing sent, the wait is not over | Says so, rests for `waitSeconds` |
| `limitReached` | Nothing sent, the hour's three codes are used up | Says so, no button |
| `ended` | Too many wrong codes, or the time went after the right one | Back to the times with a message |
| `booked` | The right code was in already; `appointmentId` is the visit | The confirmation |

`waitSeconds` is null when no more codes can go for now, also with `sent` for the hour's last one. `expiresAt` is when the
newest code runs out (UTC); the app does not count with it, as a phone's clock may be wrong. An id this salon does not
know is a 404.

```json
{"outcome":"sent","waitSeconds":60,"expiresAt":"2026-12-28T10:10:00Z","appointmentId":null}
```

## The salon (`SalonInfo`)

`GET /services` starts with the salon the host belongs to.

| Field | Meaning |
|---|---|
| `name`, `culture`, `currency`, `timeZoneId` | The salon's name, its language (the app's words follow it), its currency and its zone |
| `severalServices`, `maxServices` | Whether one booking may hold more than one service, and how many (ADR 0095) |
| `buttonColour` | The colour the salon's owner gave its buttons on the web (ADR 0105), **by name**: `purple`, `lavender`, `sage`, `blue`, `rose` or `charcoal`; `purple` for a salon that never chose (ADR 0122) |

```json
{"name":"Studio 20","culture":"en-GB","currency":"GBP","timeZoneId":"Europe/London","severalServices":false,
 "maxServices":1,"buttonColour":"sage"}
```

- **A name, not shades.** The app keeps its own copy of each colour's shades (`Salon.Mobile.Core/Look/BrandPalettes.cs`,
  copied from the `[data-accent]` blocks of the web's `Styles/app.css`). A name the app does not know, or none, wears the
  purple. A seventh colour needs both places: the web's list and stylesheet, and the app's palettes.
- It is the value the web's layout puts on `<html data-accent>`: a saved colour no longer on offer is sent as `purple`.
  It comes from the salon's cached settings, so it costs no query of its own.
- **Older servers** do not send it: the app wears the purple (or the colour it remembered from this salon's last
  answer). **Older apps** skip it and wear the purple they were built with.

## The service list (`ServiceItem`)

One item per active service, in the salon's own order: each top-level category's own services, then those of each of
its subcategories in their order, then the services without a category (ADR 0101). Options of one service sit next to
each other and share `variantGroup`.

| Field | Meaning |
|---|---|
| `categoryName` | The category the service is filed under, top-level or a subcategory ("Kids"); null for none |
| `parentCategoryName` | The top-level category `categoryName` sits under when it is a subcategory ("Hair"); null for a top-level category or none (ADR 0119) |
| `photoUrl` | The service's picture (ADR 0100): an absolute address on the salon's host, versioned like a staff photo's; null without one (ADR 0119) |
| `price`, `priceIsFrom` | The cheapest the people who offer it charge, and whether some charge more |
| `highestPrice` | Where `priceIsFrom`, the dearest of them; null where there is one price (ADR 0119). A row of options shows the cheapest `price` to the dearest `highestPrice ?? price` of its options, as `/book` does |

```json
{"id":"0193a0c0-0000-7000-8000-000000000105","name":"Girl's cut","description":null,"durationMinutes":30,
 "price":15.00,"priceIsFrom":true,"categoryName":"Kids","variantGroup":null,"variantLabel":null,"isPopular":false,
 "parentCategoryName":"Hair",
 "photoUrl":"https://studio-20.example.com/service-photo/0193a0c0-0000-7000-8000-000000000105?v=1765289000000",
 "highestPrice":18.00}
```

- **The order of the chips comes from the list.** A top-level category stands where it, or one of its subcategories,
  first appears; a subcategory where it first appears under its parent. Nothing else is sent for it.
- **A category is named, not numbered.** Top-level names are unique in a salon and a subcategory's name is unique
  under its parent, so the app keys a subcategory by both names ("Men" under Hair is not the top-level "Men").
- **Older servers** send none of `parentCategoryName`, `photoUrl` and `highestPrice`: the app reads every
  `categoryName` as a top-level category, shows letters, and says "from" on a row of options where a dearer price is
  not known. **Older apps** skip the three fields they do not know (ADR 0119).
- A subcategory switched off (or under a parent switched off) still names its parent here. The web offers no pill
  for it, the app does; its services are listed on both.

## Not in this version

Signing in, a client's list of visits, moving or cancelling inside the app (the manage link does it on the web),
payments, push notifications, the staff diary (ADR 0081 stays as it is for that).
