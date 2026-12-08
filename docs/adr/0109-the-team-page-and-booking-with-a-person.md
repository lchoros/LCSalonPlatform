# 0109. The team page and booking with a person

Status: Decided — owner may veto
Date: 2026-12-08
Issue: the owner — "staff page and about us similar to what versum do"

## Context

The pilot salon's Versum page has a "Staff" tab: a card per person with a photo, the name, a role line
("Hairdresser") and "Book an appointment", which opens the services with that person already chosen. We have faces
(ADR 0088), the staff step of the booking (ADR 0104) and the public menu (ADR 0108), but nowhere a client can meet the
team before choosing a service, and nothing to say what each person does.

## Decision

- **Two optional fields on `StaffMember`**: `Title`, the role line (at most 60 characters), and `Bio`, a few sentences
  (at most 400, a line break counting as one, plain text with tags refused). One additive migration (`StaffProfile`,
  two nullable columns). The back-office staff edit form (`Staff/EditStaff`) gets both; adding a person stays short.
  `StaffProfileRules` (Core, pure) trims them and works out the first name for the button.
- **`/team` on the salon's address** (`Features/Booking/ShowTeam`), no sign-in, 404 on the bare platform domain: the
  active people who take bookings, in the salon's order (sort order, then name), each a card with the large face, the
  name, the role line and the bio (each left out when empty), and "Book with {first name}". The handler selects only
  the id, name, role line and bio: email, phone, login, commission and calendar address never leave the database for
  this page. A salon with nobody to book says so.
- **"Staff" joins the public menu** after "About us" (Services, About us, Staff), as on Versum.
- **"Book with Anna" is `/book?staff={id}`.** The service list (`Booking/ChooseService`) then shows only the services
  that person offers (ADR 0018: everything but what a row says they do not offer), at that person's own price and
  length rather than "from", and says so in one line: "Booking with Anna · show all", where "show all" is `/book`.
  Every service link goes straight to the time page with that person (`/book/{service}?staff={id}`), so the staff
  step is not shown. Search, category tiles, pages and "Show all services" after a search that found nothing keep
  `staff=` (the shared list components, ADR 0032).
- **An id that is not a bookable person of this salon is ignored quietly**: another salon's person, someone inactive
  or not taking bookings, an unknown id, "any" or anything that is not an id give the ordinary list, and `staff=` is not
  carried into its links. Without `staff=` nothing changes. Beside `add=` (a service being added to a begun booking,
  ADR 0095) `staff=` keeps its meaning there and the list is not narrowed, even where adding is switched off and the
  address shows the ordinary list.
- `PublicBookingDefaults.BookWithPath` builds the address, so the team page and the list do not reference each other
  (one slice never references another).

## Consequences

- A person who offers nothing gets the "no services" list; the salon fixes that on the staff overrides page.
- Choosing a different person later is still possible on the time page (its staff card's **Change**).
- The count of services in the list is the person's: a person with eight services or fewer gets no search or tiles,
  as a small salon does.

## Not built

A page per person, their reviews or work photos, booking with a person from the About us page.