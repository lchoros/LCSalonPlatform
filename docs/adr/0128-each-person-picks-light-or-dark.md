# 0128. Each person picks light or dark for their own back office

Status: Decided — owner may veto
Tier: 2 (it adds a column to the logins table and changes the layout every admin page uses)
Date: 2026-12-09
Issue: the owner, 2026-12-09: "admin can pick dark light theme but just for himself, same for workers". On the look:
"maybe different color than full black … I had blue menu then color on menu items text wasn't white, just kind of blue
but light … text that nice match it, let's keep it clear … in general user should see probably white background when
booking service". Later the same day he sent a picture of a dark admin he had built elsewhere: "I did it nicely dark
theme so we can get similar dark purple I guess and text". And later still: "for light theme let's keep purple
consistent everywhere … as it was … also on dark theme try to use purple for all".

## Context

ADR 0080 kept every colour in the shared component classes of `Styles/app.css` so a dark variant could land as one
stylesheet layer. ADR 0105 put the salon's button colour on `<html data-accent>` and swapped nine `--color-brand-*`
names; it named a dark back office chosen by each person as the next step. ADR 0125 showed how to read something about
the signed-in login on every request without putting it in the cookie.

## Decision

### Whose choice, and where it applies

- **Each login's own**, every role (Owner, Manager, Receptionist, Staff). One person's choice never changes what anybody
  else sees. It follows the person to every device: it lives on their login, not in a browser.
- **The back office only**: every page the admin shell draws (everything under `/admin`). The rule is the layout's
  existing `adminShell` test, so there is one rule for both the shell and the look.
- **Always light**: the salon's public pages (`/book`, `/about`, `/team`, `/privacy`, `/my-bookings`), the sign-in and
  sign-up pages, the "not allowed" page, and the person's own password page (`/account/password`, which uses the
  public layout today, ADR 0077), even for a signed-in person who chose dark. Printed pages are always light: the dark
  layer is scoped to `@media screen`. Emails and exported files never used the stylesheet and are unchanged.
- **Three choices**: Light (the default: exactly today's look, the `<html>` tag byte for byte as before), Dark, and
  **Same as this device**, which is dark only where the phone or computer is set to dark. It costs nothing: the
  stylesheet's `own-dark` variant has two branches, `[data-theme="dark"]` and `[data-theme="device"]` under
  `prefers-color-scheme: dark`, and Tailwind writes both from one source. No script decides anything.

### Where the person chooses

- **`/admin/look`, "Light or dark"** (slice `Features/Identity/OwnLook`), `[RequireTenant]` and `[RequireSignedIn]`
  like the password page, no permission: it is the person's own. Three radios with a name, a hint and a small picture
  of each look, and Save; a plain POST form with the anti-forgery token. The login comes from the cookie's subject,
  never from the form. A value other than `light`, `dark` or `device` is refused with "Choose light, dark or the same
  as this device." and nothing is saved. After saving, the same page comes back in the new look with a confirmation
  that names it. The page links to "Change your password".
- **The way in**: "Light or dark" in the side menu under "Guide", with a half-filled circle icon. At a desk that is one
  tap; on a phone the side menu is the drawer, so it is two (Menu, then the link). No new permission and no guide
  section.

### No flash of the wrong look

The server writes the choice on `<html>` on the first byte: `data-theme="dark"` or `data-theme="device"`. A small tag
helper (`OwnLookTagHelper`, `<html own-look="@adminShell">`) does it, because Razor writes an empty `data-*` attribute
for a null value and the light page must carry nothing.

### Storage: a column on the login, read per request

- **`users.look`**, `integer NOT NULL DEFAULT 0` (0 Light, 1 Dark, 2 Same as this device), migration `UserLook`:
  additive; existing logins read as Light. The users table already has the tenant filter and RLS.
- **Read per request, not in the cookie**: `ICurrentLook` (Web.Framework, scoped, memoised for the request, like
  `ICurrentStaffMember`) asks `IOwnLookService` (Services) for the look of the signed-in subject, only when the page is
  in the back office. One small query per admin page. It returns Light for nobody signed in, no salon in scope, a
  cookie whose tenant claim is not this salon, or a login that is turned off (the query asks for an active login
  through the tenant filter). A choice made on one device shows on the next request of every other, without signing
  anybody out.
- **Auth untouched**: no claim, no change to the cookie's contents, sign-in, sign-out, roles or permissions. Changing
  the look does not rotate the security stamp. Signing out leaves nothing behind (there is no look cookie), and the
  pages a signed-out person sees are public and light.
- **Why not a small cookie written at sign-in?** It would need a write at sign-in (auth code) and on every change, and
  could disagree with the database on another device until the next sign-in; the per-request read is one indexed
  primary-key lookup and needs neither.

### The dark look

One stylesheet layer at the end of `app.css`, as ADR 0080 planned; no `dark:` utilities in the views and no colour
literals in views. Inside the `own-dark` scope the colour names the back office already speaks get quietly purple-cast values,
then a few component classes are fixed by hand where one name serves two purposes (white as a card and as words on a
button; the brand as a large fill and as small ink). Two literals that meant "the card" in light (`#fff` in the
gradient-border cards and the calendar blocks' rim) became `var(--color-white)`, identical in light.

The structure of the owner's reference picture, in purple rather than its blue ("on dark theme try to use purple for
all"): surfaces a deep aubergine slate (the brand's purple side of the wheel at very low saturation and lightness), the
side menu a step darker than the page, cards a step lighter with thin quiet edges and no shadows or glows, off-white
words with a faint purple cast and headings a touch brighter, grey secondary words of the same cast, the accent used sparingly as light ink (links, the current tab, rings), chips as a deep accent tint
with light-tint words, the current menu item a deep accent tint with a thin bright bar at its left edge and brighter
words, other menu items off-white with one-colour grey line icons, fields a step darker than the card.

Surfaces and words (the same for every button colour):

| Token | Light (unchanged) | Dark | Used for |
| --- | --- | --- | --- |
| `--color-stone-50`, `--color-slate-50` | stone-50 | `#18131d` | the page; wells inside cards |
| `--dark-sidebar` | — | `#110e15` | side menu, phone's bottom bar |
| `--color-white` | `#fff` | `#1f1a26` | cards, panels, lists, header |
| `--dark-field` | — | `#120f17` | fields and search boxes |
| `--color-stone-100`, `slate-100` | | `#282130` | hover, raised chips, tracks |
| `--color-stone-200`, `slate-200` | | `#302839` | edges, dividers |
| `--color-stone-300`, `slate-300` | | `#3e3548` | field and dashed edges |
| `--color-stone-400` | | `#5e536a` | strong edges |
| `--color-stone-500`, `slate-500` | | `#988fa3` | faint words |
| `--color-stone-600`, `slate-600` | | `#aaa2b4` | secondary words |
| `--color-stone-700`, `slate-700` | | `#c4bdcb` | words |
| `--color-stone-800`, `slate-800` | | `#dbd6e0` | words |
| `--color-stone-900`, `slate-900` | | `#edeaf1` | main words |
| `--dark-heading` (`stone-950`) | | `#f5f2f7` | page titles |
| `--dark-ink` | | `#f8f7fb` | words on a large fill |

Status colours (wash / words): green `#0f2a1f`, `#123524` / `#8ee0b0`, `#a7e8c3`, edges `#1d4a35`, `#2a6448`;
amber `#2a2010`, `#36290f`, `#4a3814` / `#f0c674`, `#f3d08f`, `#f7ddab`, edges `#6a4f1a`, `#8a6a24`; red `#2f151b`,
`#3d1a22` / `#f59aa6` (700), `#f7aab4` (800), `#f9bcc4` (900), edges `#5a2430`, `#7a3040`, `#a8485a`, `#d9667a`,
`#e88596`; emerald `#0f3328` / `#6fd6ad`, `#8fe0bf`, marks `#34b383`, `#3fbf8e`; sky `#12304a` / `#ade0fb`; blue
`#172a4d` / `#b9cff7`. The danger button is `#a23a4c` (pressed `#8f3343`) with `--dark-ink` words.

The salon's button colour in the dark (ADR 0105's six): the brand names become light tints (ink, rings, edges) and deep
tints (washes, chips); two names of the dark layer carry the large fill, muted and mid-toned, with near-white words.

| Colour | brand (ink) | strong | bright | deep | line | edge | soft | mist | pale | fill | fill pressed |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| purple | `#b3a8fa` | `#cbc4fc` | `#8c7ef0` | `#e2defe` | `#7a6fd6` | `#3d3680` | `#252052` | `#1b1a3a` | `#a196f5` | `#5446b8` | `#4a3da3` |
| lavender | `#c3bae6` | `#d6cfef` | `#9a8ccb` | `#e7e2f6` | `#8577b8` | `#433c6b` | `#28243f` | `#1d1b31` | `#b2a7de` | `#5f5496` | `#544a86` |
| sage | `#9fd0b9` | `#bce0cf` | `#6ba88c` | `#d6eee2` | `#5c937a` | `#2c5243` | `#18332b` | `#132520` | `#8cc4aa` | `#3a6a56` | `#335d4b` |
| blue | `#a5c5ea` | `#c1d8f2` | `#6c9bcc` | `#d9e7f7` | `#5d88b6` | `#2b4c70` | `#182c46` | `#132134` | `#90b6e0` | `#3b638f` | `#34587f` |
| rose | `#e6aec1` | `#efc6d4` | `#c97c97` | `#f6dfe7` | `#a86a80` | `#5e3243` | `#3a1e2a` | `#28171f` | `#dc9bb1` | `#874760` | `#783f55` |
| charcoal | `#cdc8d4` | `#e0dce5` | `#a19aab` | `#ece9f0` | `#857d90` | `#433b4e` | `#2c2535` | `#221c29` | `#b5aebe` | `#534a5e` | `#493f53` |

Charcoal in the dark is a grey of the surfaces' own faint purple cast, so it never reads as blue on them. The status
badges keep their meaning-colours from the light look (green for arrived, amber, red; "confirmed" is the light look's
blue badge, ADR 0043's palette), on deep washes.

The calendar keeps its three depths of a visit: booked on the soft tint, confirmed on the edge tint, arrived on the
fill, each with its status in words.

`DarkLookStylesheetTests` (architecture) holds the floors: every word colour at 4.5 to 1 or more on every dark surface
(page, card, raised, side menu, field); status words on their washes; for each button colour, near-white on the fill
and on the pressed fill, the ink and the pale ink on every surface, the ink on its soft and misty washes, deep words on
soft and on edge; the fill no more than half saturated; a dark set has every shade and changes no surface; the
surfaces are tonal (not black) and the words not pure white; the surfaces, edges and words lean purple (hue 260
to 300) at low saturation (0.05 to 0.3), never blue; the side menu darker than the page, the card lighter;
the light sets still come first so ADR 0105's test still reads the light set.

### Considered and left out

- **Coloured menu icons** (the owner wondered; "not sure on that"): left out. His own reference keeps them one colour,
  and so do we: grey at rest, the accent's light tint on the current item.
- **The reference picture's blue**: the owner asked for purple in the dark too; only the structure was taken.
- **A dark page for clients**: the owner wants clients on a white page; the public layout never carries the attribute.
- **Remembering the choice in a cookie**, **a `dark:` variant in each view**, **a theme script on the page**: see above.

## Consequences

- Light pages are unchanged: the compiled stylesheet differs for light only in the two `#fff` → `var(--color-white)`
  swaps (same value) and the new `.look-swatch`; the `<html>` tag of a light page is exactly as before; the side menu
  gains one link.
- One small query per admin page.
- A new colour a view adds must speak the theme's names (it already had to, ADR 0080); a hard-coded light colour in a
  view would show as a light patch in the dark and should move into a component class.

## Verified

- Integration (`OwnLookTests`, 19): default light and its markup; saved, confirmed, back on the next request and after
  signing in elsewhere; an open session on another device picks it up without signing out, stamp unchanged; one
  person's choice leaves a colleague light; every role sets its own; no token is 400; unknown values refused; public
  pages, the password page, "not allowed", missing pages and the sign-in page after signing out stay light; the
  dashboard and My day wear dark; another salon's login can neither read nor set a look, and its cookie is nobody here;
  a login turned off has none; Polish.
- Browser (`OwnLookE2ETests`): a Staff login at 390 px turns dark from the menu, signs out and in and is still dark,
  the booking page stays light, then back to light; axe clean on the owner's dashboard, day list, calendar (booked,
  confirmed and arrived visits), a client card, the till, the reminders settings and the Light or dark page, at 390 and
  1280 px, in purple and in charcoal; screenshots `own-look-*` in `tests/Salon.Tests.E2E/screenshots/`.

## Not verified

- Lavender, sage, blue and rose were checked by the contrast test only, not by eye or axe on a page.
- Pages outside the list above (reports, services, products, staff, the checkout, imports, the guide, the waitlist,
  the visit card, the consultation forms) were not looked at in dark. They speak the same vocabulary, but a view with a
  hard-coded colour would show it. The guide's pictures are pictures of the light pages.
- "Same as this device" with a device set to dark was checked by the markup test only, not in a browser.
- Safari and Firefox were not tried; the layer uses only CSS variables, `:where()` and media queries.

## Rollback

Revert the PR and run the `UserLook` migration's `Down`, which drops `users.look`. The choices are lost; nothing else
is. Leaving the column in place after a revert is also harmless: nothing reads it.

## Follow-up: the sweep (2026-12-09)

Every other back-office page was looked at in dark, by eye and by axe, at 390 and 1280 px: reports, services (list,
edit, staff prices, categories), products (list, card, edit), staff (list, edit, working hours, time off, commission),
the checkout (before and after a payment), the deposit and fee pages, sales, the counter sale, vouchers, the four
imports (clients, diary, price list, products), the guide, the waitlist (with a "take off the list" question open),
visits without an outcome, booking for a client, the visit card, clients (list, new, with the errors of an empty form),
the consultation form, My day, getting started, team logins (list, new), and every settings tab including "Logo and
colour" with a logo uploaded. "Change your password" uses the public layout and stays light, as decided above.

Fixed, all inside the dark layer of `Styles/app.css` (no view changed):

- **The menu's icons** were the accent at rest and pure white on the current item: the two rules meant to make them
  grey and the accent were written with the dark scope after `::before`, which is not a selector, so the browser
  dropped them. The same mistake made the dark rule for the focused part of a date field dead. All three now put the
  scope on the element and nest the pseudo-element under it.
- **The file pickers of the four imports** kept the light tint of the accent as a fill (their colours are utilities
  in the views, which outrank the components layer): now the muted fill with near-white words, like a primary button,
  in a small unlayered rule. The picture forms' calmer picker was already right.
- **The reports' utilisation bars** are the browser's own `<meter>`, which kept a light track: now a dark track
  (stone-100, a stone-300 edge) with an emerald mark.
- **The uploaded logo's preview** was a dark box, where a logo of dark words on a clear background disappears: it is
  shown on white again, as clients see it on the public header.
- **The coloured gradient edges** of the dashboard's and reports' stat tiles, the money panels and the setup card are
  mixed half into the dark card, so they hint at their colour without glowing.
- **The calendar's closed hours** were one step from the working card (`#18131d` on `#1f1a26`); they now take the side
  menu's `#110e15`, a clear step darker. **The chosen Day or Week** was darker
  than its track; it is now stone-300, lighter than the track, with the accent's words at 4.5:1 or more in
  every button colour.
- **The guide's pictures** (of the light pages) are drawn a touch dimmer so they do not glare.

The compiled light stylesheet is unchanged: compiled before and after from the repository root, the only lines that
left are the dead dark selectors above, and every added rule is scoped to `data-theme`. No view's markup changed.

Tests: `DarkSweepE2ETests` walks all of the pages above in dark at 390 and 1280 px, runs axe, fails on any visible box
with a light background (and on the import pickers' button and a browser-drawn meter), checks the logo preview is
white, the calendar's closed hours and switch, and the menu icon's grey; screenshots `own-look-<page>-dark-*.png`.
`DarkLookStylesheetTests` adds the calendar's pairs and the meter's.

Left, and why:

- **The reports' daily takings chart** draws its bars in stone-800, which is near-white in dark: light marks on a dark
  card, as dark marks on white in light. It reads well; dimming it would need a rule against the view's utility.
- **The amber "sensitive data" panels** of the client and consultation forms are a large deep-amber wash in dark. The
  colour carries the warning, as in light; the words keep their contrast.
- **The native checkbox** takes stone-900 as its accent, an off-white box in dark, the mirror of the light look's
  near-black one.
- Lavender, sage, blue and rose are still checked by the contrast tests only; "Same as this device", Safari and
  Firefox as before.
