# 0108. About us and the public menu

Status: Decided — owner may veto
Date: 2026-12-08
Issue: the owner — "staff page and about us similar to what versum do"

## Context

The pilot salon's page on Versum has a menu (services, about us, staff). Its "About us" says whether the salon is open
now, a short introduction, the facilities (parking, cards, child-friendly, Wi-Fi), the contact details, the opening hours
Monday to Sunday and a way to book. Our salon pages had the service list (`/book`, which is the price list too, ADR 0094)
and the salon's contact block (ADR 0027), and no page that says who the salon is. We keep our own look and words.

## Decision

- **`/about` on the salon's address** (`Features/Booking/ShowAbout`), no sign-in, 404 on the bare platform domain.
  It shows the salon's name; "Open now · closes 18:00", "Closed now · opens at 09:30" (later today) or "Closed now ·
  opens Tue 09:30" in the salon's time zone; the owner's intro; the ticked facilities; the contact details; the opening
  hours; and "Book an appointment" to `/book`. A block with nothing in it is left out (no intro, no facilities, no
  address and no link, no hours).
- **Opening hours are read off the rota.** The salon keeps no table of opening hours, and adding one would be a second
  place to keep up to date. `OpeningHours.Week` (Core, pure) takes the weekly working hours of the people who are active
  and take bookings: a weekday runs from the earliest start to the latest end of anybody working it, a day nobody works
  says "Closed". A gap (a lunch break with one person in) still counts as open, because the table says so. Time off and
  one-off changes do not move the table; the page says "Our team's usual week" and that the free times show when you
  book. Without any hours the page says nothing about hours or "open now". `OpeningHours.At` answers open or closed at a
  local time, looking up to a week ahead; `OpenStatusFormatter` (Services) words it, so both are unit tested.
- **What the owner writes** goes in `AboutSettings` through `ISettingService` (no migration): an intro (plain text, at
  most 600 characters counting a line break as one, tags refused), facilities as `[Flags] Amenities` from a fixed list
  (parking, card payments, child-friendly, Wi-Fi, step-free access, so both languages have the words), and one optional
  link to the salon's page on a social network: a whole https address with a real host name, no user name or password,
  at most 200 characters, shown as "facebook.com/studio20" and opened in a new tab with `noopener noreferrer`.
- **A settings tab "About us"** (`Features/Settings/AboutUs`, `admin/settings/about-us`), owner only
  (`Settings.Manage`), after "Salon details": the intro, the ticks, the link and a way to the page as clients see it.
  FluentValidation with localized messages; a tick that is not a facility of the list is refused in our words.
- **Contact details are the salon details** (ADR 0027): address, map, phone and email of the main location, plus the one
  link. Nothing is typed twice.
- **A public menu** (`PublicMenuViewComponent`): Services (`/book`) and About us (`/about`), the page you are on
  underlined (`aria-current="page"`), as a row under the salon's name in the header. It is on a salon's public pages
  only: not on the bare domain, not inside a booking's focused steps (ADR 0094: those have no header at all), not in the
  back office and not on the staff sign-in pages under `/account`. ADR 0109 adds "Staff". The layout only asks for the
  component, so it stays thin (ADR 0043).

## Consequences

- An owner whose rota is not filled in sees no hours on the page, which is honest; the getting started page (ADR 0068)
  already asks for the team's hours.
- The hours shown may be wider than the salon's door hours (someone starting early for a colour), and a bank holiday is
  not shown. If a pilot salon needs exact door hours, a table of its own can be added later and preferred over the rota.
- The intro is plain text only: no links or bold. A rich text editor would be a new dependency and a sanitising problem.

## Not built

Photos of the salon, more than one social link, a map embed (it would load a third-party script), bank holidays.