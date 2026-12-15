# 0132. A salon's own logo

Status: Decided — owner may veto
Date: 2026-12-09
Issue: the owner, 2026-12-09 — "user should be able to upload own logo"; then "please add info on size limits etc"

## Context

A salon's public pages (`/book`, `/about`, `/team`, "My bookings" and its sign-in) say who the salon is with its name
as text at the top (ADR 0014, ADR 0108). A salon has a logo on its door, its cards and its social pages, and the page a
client books on should look like the same salon. Staff faces (ADR 0088), service pictures (ADR 0100) and the salon's
photos (ADR 0117) already answered how an uploaded picture is judged, stored, served and cached; ADR 0121 made a large
picture smaller in the browser. A logo asks the same questions, with two of its own: it is usually a PNG on a clear
background, which must stay clear, and its shape is anything from a square to a long strip, which the header must hold
without moving the menu.

## Decision

- **Where the owner does it:** the Look tab (`/admin/settings/look`, ADR 0105), under the button colours, behind
  `Settings.Manage` (owner only, the tab's own permission). The tab and its menu entry are now called "Logo and colour"
  ("Logo i kolor"); the colours keep their heading "Button colour". The section shows the current logo as clients see
  it (on white, with the salon's name as its alt text), a file field with the limits said in words before a file is
  picked, "Upload logo", and, when there is a logo, "Remove logo", which asks first with the back office's no-script
  confirm (ADR 0092, ADR 0123). A new upload replaces the logo. A slice owns the posts (`Settings/SalonLogo`:
  `POST /admin/settings/look/logo` and `…/logo/remove`, anti-forgery as everywhere, ADR 0106); a view component
  (`SalonLogoForm`) puts the form on the tab; the addresses and the keys of the answers are named once in
  `SalonLogoForm` (Web.Framework), as for the photos. Every answer goes back to `#salon-logo` with its confirmation or
  refusal under keys of its own.
- **The file, by the rule every picture follows** (`PictureRules`): PNG, JPEG or WebP told by the first bytes, never by
  the name or the browser's type; at most **512 KB**; stored as sent, never re-encoded. One more check: the picture's
  width and height are read from its header (`PictureSize.Read`: a PNG's IHDR, a JPEG's frame header, the three forms of
  WebP), without decoding it. A file whose size cannot be read is refused as "not a PNG, JPEG or WebP picture": it is
  damaged or not what it claims, and the header could not give it a box.
- **No SVG.** An SVG is a document that can carry script and links; served from the salon's own host it would be the
  first user-written markup the product serves. The picker offers PNG, JPEG and WebP only; the hint says "SVG files are
  not accepted"; the refusal says to save the logo as a PNG first.
- **What the owner is told before picking a file** (the owner's second request), from the same constants the checks use,
  so the words cannot drift from the rule (an integration test compares them): the three formats, the 512 KB cap
  (`PictureRules.MaxKilobytes`), that SVG is refused, that a wide logo on a transparent background looks best at least
  **80 px** tall (`SalonLogoRules.RecommendedMinHeight`, twice the height shown), and that a larger file is made smaller
  automatically as it is sent, to at most **600 px** on its longest side (`PictureRules.LogoLongestSide`), keeping its
  transparent background. The refusals name the limit ("That logo is larger than 512 KB."). The three older picture
  forms (staff face, service picture, salon photos) already say their formats and the 512 KB cap beside the field, from
  their own constants, so they are unchanged.
- **Made smaller in the browser, and still clear.** The input opts in to ADR 0121's script with `shrink-picture="Logo"`;
  the tag helper also writes `data-shrink-keep-clear="true"` for a logo only. For such an input a PNG or WebP over the
  cap is drawn on a *clear* canvas (not on white) and encoded as a PNG, then as a WebP at the three qualities, at each
  size down from 600 px by fifths; the first copy that fits is sent, named `.png` or `.webp`. A JPEG logo, which has no
  clear parts, takes the JPEG path as before. A logo under the cap is sent as chosen, byte for byte. The faces, service
  pictures and photos behave exactly as before (a large see-through PNG among them still becomes a JPEG on white).
  So a transparent logo stays transparent on both ways in: untouched when small, a PNG or WebP with alpha when large; the
  server never re-encodes either. A browser test proves it by reading the stored logo back on a canvas.
- **Storage: its own small table**, `salon_logos` (`SalonLogo`: content type, bytes, width, height, `UpdatedAt`; UUIDv7
  id), tenant-owned (`ITenantEntity`, the global filter), with a **unique index on `tenant_id`** (the tenant index every
  tenant table has, made unique: one logo per salon), a foreign key to `tenants` and the forced `tenant_isolation`
  row-level-security policy (ADR 0002). The `salon_photos` table was not reused: its rows are a gallery with a required
  description, a place 1 to n and a cap of eight, and a logo would have needed a marker that every gallery query then
  had to leave out. Two uploads at once queue on a transaction-scoped advisory lock (`pg_advisory_xact_lock(132, …)`,
  as the gallery does), so the second replaces the first instead of meeting the unique index; a replacement is stamped
  strictly later than the logo it replaces (`PictureRules.NextStamp`).
- **Serving** (`Booking/ShowSalonLogo`): `GET /salon-logo/{id}?v={version}` on the salon's own host, with exactly the
  answer of a salon photo: through the tenant filter (another salon's id is a 404 on any host, and the bare platform
  domain has no salon), the stored content type, `nosniff`, `default-src 'none'; style-src 'unsafe-inline'; sandbox`,
  `public, max-age=31536000, immutable` under the current version, `no-cache` with an ETag otherwise, `private` for a
  signed-in user. The version is `UpdatedAt` in Unix milliseconds, so a new logo has a new address and no cache shows an
  old one.
- **Where it shows:** at the start of the public header of the salon's pages, in place of the name, in the same link to
  `/` and with the salon's name as its alt text (so the link's name is unchanged for a screen reader). The layout asks a
  view component (`SalonBrand`) for it, which reads the logo's id, version and size (one small query, never the bytes).
  Its box comes from its shape (`SalonLogoRules.Box`): **40 px** tall and as wide as the shape asks, at most **240 px**
  wide (then less tall); the box is written as the image's `width` and `height`, so the header keeps its place while the
  picture loads, and `object-contain` keeps a picture whose pixels disagree with its header (a JPEG turned by its EXIF
  note) inside it. On a phone the stylesheet narrows the widest to **160 px** (`max-w-40`, `sm:max-w-60`), the height
  following the shape. The header's line is 44 px with the name or the logo, so it is no taller. Without a logo the
  header carries the very same link element as before, character for character (an integration test pins it). The booking's focused steps
  have no header (ADR 0094) and so no logo; a signed-in member of staff looking at the public pages still sees the
  platform's name there, as before.

## Not done here

- The back office's side menu and top bar, emails and their footers, receipts and printouts, the client and staff apps
  (and `/api/v1`), the browser tab's icon, and the platform's own pages keep their text or the platform brand. (The
  side menu, the top bar, the emails to clients and the receipt came later: see "Follow-up" below.)
- No cropping or editing of the logo, no separate logo for a dark background (the dark layer for the back office is its
  own lane), no SVG.

## Data

- A logo is not personal data: it belongs to the salon. Client erasure and a client's copy (ADR 0062) do not touch it;
  the salon's export (ADR 0051) leaves pictures out, as it does for the other pictures.
- Removed means deleted: the row and its bytes go in one statement; there is no history. A copy a browser cached under
  its versioned address stays in that browser.
- The database grows by at most 512 KB per salon. Backups carry the logo. The demo seeder adds none.

## Consequences

- One more query per public page view for a visitor on a salon's host (indexed, four small columns). If it ever shows
  up, the entry can be cached per tenant beside the settings and cleared on upload and remove.
- **Not verified:** Safari (WebP encoding from a canvas is missing in older Safari; the PNG is tried first, and a
  browser that cannot write the kind asked for is skipped by the type check), Firefox, and real camera files.

## Follow-up: the logo in more places

Date: 2026-12-09. No migration, no new setting, no new resource key (the only words are the salon's name and the
platform's name, both already there).

- **The back office's side menu and the phone's top bar.** The salon's logo stands at the top of the side menu (in the
  same link to `/admin`) and of the phone's top bar (beside the menu button, no link, as before) in place of the
  platform's name, with **the salon's name** as its alt text: the picture is the salon's, so the menu's link is now
  named by the salon. Its box is `SalonLogoRules.MenuBox`: **32 px** tall (`MenuHeight`) and at most **160 px** wide
  (`MenuMaxWidth`; the menu is 256 px), written as the image's `width` and `height` so nothing moves while it loads;
  the 80 px the owner is asked for stays twice the height shown. The top bar is as tall with the logo as with the name.
  A view component (`BackOfficeLogo`, places `Sidebar`, `TopBar`, `Receipt`) draws it from the layout; without a logo
  it writes the very same elements as before, character for character (an integration test pins both). Every role sees
  it; it changes nothing about who may open what.
- **A quiet light plate in the dark only.** A logo is chosen to be seen on white (the owner sees it on white on the Look
  tab, clients on white on the public pages). On the dark side menu (ADR 0128) a dark logo on a clear background would
  vanish, so the logo sits in a `.salon-logo-plate`: in the light look it draws nothing (no colour, no padding: the
  light look is unchanged); in the dark one it is a small rounded near-white plate (`--dark-ink`, 2 × 6 px of padding),
  so the logo looks as it does on the public page. It is one small rule set inside the dark layer, placed after the
  side menu's own dark rule, and like the whole layer it is for screens only. A light logo made for dark backgrounds
  would be faint on the plate, but it would already be invisible on the white public header, so an owner would not
  upload one; a separate logo for dark backgrounds stays out of scope.
- **Emails to clients.** The emails have no layout of their own: each template is plain text and one shared function
  (`EmailBodies.ToHtml`, ADR 0025) makes the HTML part. The logo is added there and nowhere else, through one service
  (`IClientEmailHtml`) that every email to a client now passes through: the confirmation, the reminders, the moved and
  cancelled messages (all via `AppointmentNotifier`), the personal link (ADR 0113) and the receipt (ADR 0070). (A
  waitlist offer is a text only.) None of the templates changed. The HTML part starts with
  `<p><img src="https://<slug>.<domain>/salon-logo/{id}?v={version}" alt="<salon name>" width height></p>`, the public
  header's box (40 px tall, at most 240 wide), the address built by `IPublicUrlBuilder` from the existing public route
  (its path is now named once in `SalonLogoPaths` in Services, which the web's `SalonLogoAddress` uses too); an address
  that is not an absolute http(s) one is refused. The plain-text part is untouched. Without a logo the HTML part is
  byte for byte what it was. The owner's daily summary is not a client email and is unchanged; an architecture test
  keeps `EmailBodies.ToHtml` to the shared composer and that summary. A mail program that blocks pictures shows the
  salon's name instead.
- **The receipt** (`/admin/payments/receipt/{id}`): the logo at the top of the receipt, above the salon's name, which
  stays in words; its alt text is empty because the name is written right under it. It prints on white: the plate and
  the whole dark layer are for screens only.
- **One query per page.** `ISalonLogoService.CurrentAsync` now remembers what it read for the rest of the scope (a
  request, a job's salon), per salon, and forgets it when it changes the logo: the side menu, the top bar, the receipt
  and the Look tab's form share one indexed read, and a reminder pass reads it once for all its emails.
- **Still not done:** the client and staff apps (and `/api/v1`) — showing the logo there is a change to the API
  contract and so **Tier 2**, owner only; the browser tab's icon; the platform's own pages; SMS (text only).
- **Verified:** integration (`SalonLogoInMorePlacesTests`: the menu and the bar with and without a logo for every role,
  a very wide logo, another salon's back office, emails and receipt; one read per scope and afresh after a change;
  reminder, personal link and receipt emails with the absolute address; without a logo the email is exactly as before;
  another salon's email; the receipt with and without), unit (`MenuBox`, `EmailBodies` with a logo, the shared path),
  architecture (one composer; the plate in the dark only), browser (`SalonLogoBackOfficeE2ETests`: 390 and 1280 px,
  light and dark, the dashboard, the phone's drawer and the receipt, axe clean, the plate drawn in the dark only, the
  receipt printed from the dark look on white; screenshots `admin-logo-*` and `receipt-logo-*`).
- **Not verified:** how real mail programs (Gmail, Outlook, Apple Mail) show the picture and its proxying; "Same as this
  device" in a browser set to dark (the plate follows the same variant, checked by the markup only).

## Rollback

Additive migration `SalonLogos`: one table, its unique tenant index, the foreign key to `tenants` and the
row-level-security policy. `Down` drops the policy and the table; the logos are lost and nothing else refers to them.
The code before this change never reads the table, so rolling the code back without the migration is also safe: the
header goes back to the name as text. Rolling back only the script change makes a large logo a JPEG on white again.
