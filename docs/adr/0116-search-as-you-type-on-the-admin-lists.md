# 0116. Search as you type on the admin lists

Status: Decided — owner may veto
Date: 2026-12-09
Issue: the owner (2026-12-08) asked for "modern filtering". ADR 0114 gave `/book` search as you type and left the admin
lists out ("Not built: live search on the admin lists"). The desk types names all day, so the orchestrator decided the
back office should behave the same.

## Context

ADR 0114 made search as you type an opt-in of the shared search partial: `SearchBoxModel.Live` puts the class
`is-live` on the form, and `swap-part.js` (ADR 0103) then asks for the list 300 ms after the last key, replaces the
address instead of adding a history step per pause, and never replaces the field being typed in. The script accepts
any GET form inside `data-swap` whose `type="search"` field sits in a form with the class `is-live`; it does not need
the shared partial.

ADR 0103 sets the safety rule: a page whose own script binds to elements inside `<main>` must not swap until that
script listens on the document. Only four pages load a script of their own (the calendar, the calendar card, the
booking's time page, the message template editor); none of them has a search.

Every admin search, found by `_SearchBox`, `type="search"` and `data-swap`:

| Page | Search | Swaps today | Own script | Live now |
| --- | --- | --- | --- | --- |
| Clients, `/admin/clients` (`Clients/SearchClients`) | its own form `client-search-form` | yes | no | **yes** |
| Services, `/admin/services` (`Catalog/ListServices`) | `_SearchBox` | yes | no | **yes** |
| Products, `/admin/products` (`Products/ListProducts`) | `_SearchBox` | yes | no | **yes** |
| Vouchers, `/admin/payments/vouchers` (`Payments/Vouchers`) | `_SearchBox` | yes | no | **yes** |
| New appointment, `/admin/appointments/new` (`Appointments/BookForClient`), the client step | its own form `client-search-form` | yes | no | **yes** |
| Merge a client, `/admin/clients/{id}/merge` (`Clients/MergeClients`) | its own form `merge-search-form` | no | no | no |

The staff list has no search.

## Decision

- **Live search on the five admin searches that already swap.** For the three lists built on `_SearchBox` it is
  `{ Live = true }` where the controller builds its `SearchBoxModel`; for the two pages with their own form it is the
  class `is-live` on that form. The default of `SearchBoxModel.Live` stays false, so no list switches on by accident.
  Everything ADR 0114 says about the field (kept, focus and caret held, a newer question wins, the address replaced,
  "Clear" keeping the focus, no scroll while typing, the plain form without script) applies unchanged.
- **The merge search stays as it is.** It does not swap (ADR 0103 did not opt it in), so making it live would also
  make it swap: a second change on a page used rarely. It keeps Enter. A later change can add `data-swap` and
  `is-live` together.
- **The desk's new-appointment form is included.** It is the page where the desk types a client's name most, and it
  has no script of its own. Its service, person and day form below the client search is a second form: a swap of the
  client step puts the server's choices back in it, so a service picked but not yet sent is reset. Enter does exactly
  the same today (and so does the page without script, whose hidden fields carry the server's values), so typing
  does not lose anything Enter did not; it only happens without the key.
- **Empty results read well as they are.** Clients: "No clients match “x”." (also on the new-appointment form, with
  "Add a new client"); services: "No services match." with "Show all services"; products: "No products match."
  with "Show all products"; vouchers: "No vouchers here.". No new strings.
- **Screen readers**: the status line of ADR 0103 says "Updated." and, where the list has a pager, its summary. The
  admin lists add no `data-swap-summary`; their tiles keep no counts (ADR 0114 kept those to `/book`).

## Consequences

- One line per list or form; no new string, script, style, migration or dependency. `/book`, the booking API,
  `Salon.Api.Contracts` and the mobile app are untouched.
- One integration test of ADR 0114 asserted the admin service list was not live; it now asserts it is, and still
  that its tiles carry no counts.
- A typed search fetches the whole page every pause, as Enter did once. The admin lists are small (clients at most 20
  rows, the others paged); on a slow host the list catches up while the field stays as typed.
- The service and product lists show the search only when they hold anything, as before.

## Alternatives considered

- **Flip the default of `SearchBoxModel.Live` to true**: one line, but every future list would be live without
  anyone deciding it, and `/book` already says so itself.
- **Move the client searches onto `_SearchBox`**: a redesign of two forms (labels, the "Search" button, layout); not
  needed for the behaviour.
- **Make the merge search live too**: it would first have to swap; left for a change of its own.
- **Carry the new-appointment form's unsent choices across a client search**: a fix for an existing behaviour that
  Enter has too; out of scope.

## Rollback

Remove `{ Live = true }` from `ListServicesController`, `ListProductsController` and `VouchersController`, and the
class `is-live` from `Clients/SearchClients/Index.cshtml` and `Appointments/BookForClient/New.cshtml`: each search is
Enter-only again. Nothing touches data.
