# 0124. The clients list has pages and a last visit

Status: Decided — owner may veto
Date: 2026-12-09

## Context

`/admin/clients` (`Clients/SearchClients`) showed at most 20 clients, A–Z, with no pager and nothing saying there were
more: after an import from Booksy the owner only ever saw the A's. Every row read "Last visit: —", hard-coded. The other
admin lists page through the shared components of ADR 0032, and the client card and the client file already know the
last visit (ADR 0017, ADR 0051).

## Decision

- **Pages of 20** (`Pages.DefaultPageSize`), the size of the other lists of rows (vouchers, the waiting list, visits
  without an outcome); the card grids (services, products) use 24. The shared `_Pager` shows "Page n of m", previous,
  next and "1 to 20 of 45". The search, the order and the page are in the address (`?sort=recent&q=brown&page=2`), built
  by `ListUrl`, so Back works and a page can be linked; page 1 and A–Z are the bare address. A page that does not exist
  is moved to the nearest one that does (`Pages.Clamp`), as on every other list.
- **Counted and cut in the database**, through a new `IClientService.ListAsync`: one `count(*)` and one statement for
  the page's rows with their last visits. Both go through the tenant filter, so another salon's clients are neither
  listed nor counted. The same clients as the search: merged and erased cards stay out.
- **The order** is last name, first name, then the id, so namesakes keep their place between pages.
- **The last visit is the latest completed visit**, the same rule as the card and the client file: a visit counts once
  it was marked completed. Cancelled visits (by the client or the salon), no-shows and visits still booked, confirmed
  or arrived never count, whenever they are; a visit left without an outcome counts once the desk gives it one. Shown as
  the day in the salon's zone (a visit at 23:30 UTC in July is the next day in London), "—" when there is none.
- **"Recent visit first"**, a second filter tile beside "A–Z" (`_FilterTiles`, `?sort=recent`): the latest visit first,
  clients without one after, A–Z. The search form carries the order as a hidden field, so a search keeps it.
- **The page keeps its own search form**, not `_SearchBox`. The live search of ADR 0116 is held to the form's test id
  (`client-search-form`), the field id `q` and the visible label "Search by name or phone number"; the shared partial
  has another test id, the id `list-search` and a hidden label. Moving it would change what those tests assert, for
  no gain to the desk.
- **Other callers of `SearchAsync` keep it unchanged**: the desk's new-appointment client step (`BookForClient`, 10
  matches) and the merge search (`MergeClients`, 20). Both want the best few matches, not a
  paged list; `SearchAsync` now shares its matching rule with `ListAsync` and nothing else changed.
- A row without a phone number no longer shows a bare "—" before the last visit.

## Query shape and indexes

- A–Z: the page is cut in a subquery on `(tenant_id, last_name, first_name)`, and only its 20 rows look their last
  visit up in a correlated `max(start_at)` on `(tenant_id, client_id)` of the appointments. Measured on 5,000 clients
  and 30,000 visits, page 101: 0.9 ms, 20 look-ups.
- Recent visit first: the completed visits are grouped once per client (a hash aggregate of the salon's completed
  visits) and left-joined; then sorted. Same data: 6.7 ms.
- No index added and no migration. If a salon ever has hundreds of thousands of visits, a partial index on
  `appointments (tenant_id, client_id, start_at) WHERE status = 4` would serve both.

## Consequences

- New strings in en-GB and pl-PL: the order's label and its two tiles.
- The list fetches two statements per view instead of one; both are cheap and the page is small.

## Alternatives considered

- **A last-visit column on `clients`** kept up by events: no join at all, but a second truth to keep right through
  merges, imports, corrections and undo; the query is fast enough without it.
- **Paging in memory** as the services list does: a salon has thousands of clients, not tens.
- **Changing `SearchAsync`** to page: the new-appointment and merge searches would have had to learn about pages they
  do not show.

## Rollback

Revert the PR. No data, migration or setting is involved.
