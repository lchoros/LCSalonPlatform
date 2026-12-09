# 0119. Categories, pictures and price ranges in the client app's service list

Status: Decided — owner may veto (Tier 2: it changes the `/api/v1/booking` contract; the owner approves the PR)
Date: 2026-12-09
Issue: ADR 0118's live run — the app's chips read "Kids, Men, Women, Brows" where the web's `/book` offers "Hair" and
then Hair's subcategories; the app cannot show a service's picture; a row of options said "from £9.00" and the option
names where the web says "£9.00 – £11.00" and "Options: 2".

## Context

`GET /api/v1/booking/services` (ADR 0097) sent each service its own category's name only (`ServiceItem.CategoryName`,
"Kids" for a service filed under Hair › Kids), no picture, and the cheapest price with a "from" flag. The web's list
(`Features/Booking/ChooseService`) knows the parent (ADR 0101), the picture (ADR 0100) and the dearest price of each
service (`PriceSpan.Max`), and shows tiles, a second row of subcategories, counts and headings (ADR 0114). The app
already holds the whole list and filters on the phone, so what it lacked was data, not round trips.

## Decision

### The contract: three optional fields at the end of `ServiceItem`

| Field | JSON | Meaning |
|---|---|---|
| `ParentCategoryName` | `parentCategoryName` | The top-level category `CategoryName` sits under when it is a subcategory; null for a top-level category or none |
| `PhotoUrl` | `photoUrl` | The service's picture: an absolute address on the salon's host, `/service-photo/{id}?v={version}`, built as `StaffItem.PhotoUrl` is (`IPublicUrlBuilder.SalonUrl`); null without one |
| `HighestPrice` | `highestPrice` | Where `PriceIsFrom`, the dearest any of the people who offer it charge; null where there is one price |

```json
{"id":"…","name":"Girl's cut","description":null,"durationMinutes":30,"price":15.00,"priceIsFrom":true,
 "categoryName":"Kids","variantGroup":null,"variantLabel":null,"isPopular":false,
 "parentCategoryName":"Hair","photoUrl":"https://studio-20.example.com/service-photo/…?v=1765289000000","highestPrice":18.00}
```

- `CategoryName` keeps its meaning. A service without a parent, a picture or a dearer price has the old ten fields
  unchanged, then three nulls (an integration test reads the JSON's property names and values).
- **`HighestPrice` was not in the brief**; it is added because the group row's range cannot otherwise be told right
  when people charge differently (the web's range is `min(PriceSpan.Min)` to `max(PriceSpan.Max)`). Without it the app
  would have to show "from" or a range that is too low. It is null in the ordinary case, so the "old shape plus nulls"
  rule holds. The owner may drop it: the app then says "from" for such a group, as before.
- **No category ids or order numbers.** The list already comes in the catalogue's order (`ServiceGrouping`: each
  top-level category's own services, then each of its subcategories' in their order, then the uncategorised), so a
  category's place is where it first appears. Top-level names are unique in a salon and a subcategory's under its
  parent (ADR 0101), so the app keys a subcategory by both names.
- The handler reads the picture versions with `IServicePhotoService.VersionsAsync` (one small query, never the
  bytes), as `/book` does; the parent comes from `CatalogueEntry.Parent`; the dearest price from the `PriceSpan`s it
  already read. Nothing else changes: no other endpoint, no web page, nothing about how photos are stored or served.
- Tenant isolation is the tenant filter's, as before: services, categories and picture versions are all read
  through it. A test puts a subcategory and a picture in a second salon and checks that neither its names, its ids,
  its host nor its picture appear in the first salon's list, and that each salon's picture address is on its own host
  and another salon's picture is a 404.

### Why this is safe for apps already built

- **Additive and at the end**: an app built before this change deserializes with `System.Text.Json`, which skips
  properties it does not know (and the app's source-generated context has no `UnmappedMemberHandling.Disallow`). Its
  own test reads a services answer with the three fields plus an unknown one.
- **Same meanings**: `CategoryName`, `Price` and `PriceIsFrom` say exactly what they said; an old app shows exactly
  what it showed (the subcategory names as flat chips).
- **A new app against an old server**: the three fields default to null (constructor defaults on the record), and
  the app then behaves as before: flat chips from `CategoryName`, letters only, "from" on a group with a "from"
  option. Tested with the new fields stripped.

### The app

- **Chips as the web's tiles** (ADR 0101, 0114): the first row is All, Popular (as before, when any is ticked) and the
  top-level categories; choosing one with subcategories adds a second row "All Hair, Kids, Men, Women" (Polish
  "Hair: wszystkie", the web's `Booking.Public.AllInCategory`). A chosen category with no subcategory chosen lists its
  own services first, then each subcategory's under a heading; a subcategory with nothing found under the search has
  no heading. A subcategory, Popular and All are one run without headings. Choosing a first-row chip starts again at
  "All …". The app's search also matches the parent's name, so "hair" finds Hair's subcategories.
- **Counts on every chip**, counted locally over what the search finds (the app's own search rule, unchanged), a row
  of options once. A chip with nothing stays, pale (stone border and text, the web's colours). The chip's accessible
  name says the count in words: "Hair, 5 services" / "Hair, usługi: 5" (the web's `Booking.Public.TileCount`).
- **The picture or the letter** in the web's 32 px circle (`.service-dot`): the letter (the web's `Monogram` rule,
  after any code before a colon) is always drawn, and the picture is laid over it by MAUI's own image loading
  (`ImageSource.FromUri`, cached, in the background). The circle has a fixed size, so rows do not jump, and a picture
  that fails or is missing leaves the letter. A row of options takes its first option's picture that has one, as on
  the web. The description sheet shows it larger (240, rounded square), as the web's sheet does. No new package.
- **A row of options** says the range of its prices ("£55.00 – £147.00", or one price when they are equal; the web's
  `Booking.Public.PriceRange`) and "Options: 3" (`Booking.Public.Variants`, "Warianty: 3"; the web has no plural forms
  for it), now under the name. Its options keep their own prices with "from".
- **The demo salon** files the ladies' cut under Hair › Women and a new men's cut under Hair › Men, with the colour
  options in Hair itself; the gel manicure and the brows carry a picture: a 96 px colour fade drawn in code as a PNG
  (`DemoPictures`, its own CRC and zlib, no file and no download) in a `data:` address, which the app's picture
  converter reads from its bytes. Chloe's dearer prices are said as `HighestPrice`.
- Two existing assertions changed by decision, not weakened: `ServicesScreenTests` now expects the Gel group's
  "£25.00 – £35.00" and "Options: 2" instead of "from £25.00" and "Options: Short, Long".

## Consequences

- New words in both languages: `Common.PriceRange`, `Services.AllIn`, `Services.Subcategories`,
  `Services.ChipCountOne`, `Services.ChipCountMany`; `Services.Options` now takes a count.
- The live run (local host, `salon_dev_maui`, seeded `studio-20`): chips "All 47, Hair 26, Brows 6, Eyelashes, …",
  Hair's second row "All Hair 26, Kids 3, Men 4, Women 19", the KIDS and MEN headings, "£9.00 – £11.00" and
  "Options: 2", a booking to the done screen. The seeded salon has no service photos, so the live pictures show
  letters only; pictures are shown by the demo set and proven by the API's test that the address serves the bytes.
- Known difference: a subcategory switched off (or under a parent switched off) still names its parent in the API,
  so the app offers a chip for it where the web offers none; its services are listed on both.
- Not seen: Android and iOS running (no emulator, phone or Mac here); the Android target compiles. Against a local
  host the picture addresses are on `studio-20.localhost`, which an emulator cannot reach (as staff photos).

## Rollback

Revert the app commits to return to flat chips and letters; the API's three fields can stay (older apps ignore
them) or be reverted with the mapper and the three tests, nothing stored changes.
