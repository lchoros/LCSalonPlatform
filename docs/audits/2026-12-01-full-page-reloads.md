# Full page loads for small changes of view — audit, 2026-12-01

Asked by the owner: "changing service category you can see a lag when page is reloaded … please identify others in
the system." Every place below is a link or GET form to the **same page with another query**; each tap loaded the
whole document again. How often a user hits it is an estimate from the flows (there is no usage data yet).

Mechanism chosen for every "fix now" (ADR 0103): the control gets `data-swap`; `swap-part.js` fetches the same
address and replaces only the parts of `<main>` that differ, pushes the address, and falls back to following the link
on anything unexpected. Without script nothing changes. htmx is named in CLAUDE.md but is not shipped in the
repository, and adding it would be a new runtime dependency, so it was not used. Client-side show/hide was not chosen
for `/book`: the list is paged (twelve entries), so not every category's services are in the page.

## Public booking

| Page | Control | What reloaded | How often | Verdict |
|---|---|---|---|---|
| `/book` | category / "Popular" tiles | whole page | most clients, 1–3 taps a booking | **Fixed** (shared `_FilterTiles`) |
| `/book` | search, its "Clear" | whole page | some clients | **Fixed** (shared `_SearchBox`) |
| `/book` | pager | whole page | salons with more than twelve entries | **Fixed** (shared `_Pager`) |
| `/book` | "Show all" after a search found nothing | whole page | rare | Leave: rare, and the file is being edited by two other lanes today |
| `/book/{id}` | days, arrows, times, people | — | every booking | Already swapped by `booking-slots.js` (ADR 0094 stage 6, ADR 0096) |
| `/book/change/{token}` | day strip, person picker | whole page | a client moving a visit | **Fixed** (two attributes) |
| Client portal | — | — | — | No same-page filters; not touched (another lane owns it) |

## Admin

| Page | Control | What reloaded | How often | Verdict |
|---|---|---|---|---|
| Day list `/admin/appointments` | today, previous, next day | whole page | the desk, many times a day | **Fixed** |
| Desk booking `/admin/appointments/new` | client search, choosing a match, "Change", "Show times", "next free day" | whole page, back to the top of a long form | several times a day | **Fixed**; the slots no longer need scrolling back to |
| Clients `/admin/clients` | search | whole page | daily | **Fixed** |
| Services `/admin/services` | search, category tiles, pager | whole page | weekly | **Fixed** (shared partials) |
| Products, gift vouchers | search, tiles, pager | whole page | weekly | **Fixed** (shared partials) |
| Waiting list, visits without an outcome, a product's movements | pager | whole page | occasional | **Fixed** (shared `_Pager`) |
| Cash-up `/admin/payments/cash-up` | previous, next, today | whole page | daily, at closing | **Fixed** |
| Reports `/admin/reports` | period tiles, custom period | whole page | weekly | **Fixed**; the server still computes the whole report (it all depends on the period) |
| Calendar `/admin/appointments/calendar` | today, arrows, day/week, person, day headings | whole page | the desk, many times a day | **Fix later**: `calendar-drag.js` binds to the grid's elements at load, so swapped blocks would lose drag and drop. It already cross-fades between documents (ADR 0092). Next step: make the drag script listen on the document, then add `data-swap` to its bar |
| Calendar card | "move" form (auto-submit) | whole page | occasional | Fix later, with the calendar (`auto-submit.js` binds per form at load) |
| Section tabs (every module), settings menu | tab links | whole page | often | Leave: these are different pages (other path, title, menu state); the cross-document fade of ADR 0092 already smooths them in Chromium and Safari |
| Merge clients | search | whole page | rare | Leave: rare |

## Server side

| Handler | Finding | Verdict |
|---|---|---|
| `ChooseServiceHandler` (`/book`) | read staff prices (`PriceSpansAsync`: the services again, bookable staff, overrides) for **every** active service on every tile, search or page | **Fixed**: priced only for the entries of the page shown |
| `PriceSpansAsync` | reads the services again that the caller already holds | Fix later: an overload taking the services; touches a shared service used by other slices |
| Admin services, products lists | load the whole table and cut a page in memory | Leave: ADR 0032 chose this for tens of rows; revisit at thousands |
| Day list | one query per kind (visits, kept times, staff, clients, services); no N+1 | Leave |
| Day list view components (no-outcome note, setup note, waiting-list link) | re-run on every day change although they do not depend on the day; the setup note makes several small counts | Fix later if the day arrows still feel slow: the setup note could be cached per salon for a minute |
