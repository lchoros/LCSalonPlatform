# 0147. The diary keeps itself current

Status: Decided — owner may veto (2026-12-23), Tier 1 (a new behaviour on an existing screen, no migration, no new dependency)
Date: 2026-12-23
Issue: PLAN, admin calendar: "remaining: … live updates". A reception screen keeps the diary open all day; a visit
booked online, or at another desk, did not appear until someone reloaded.

## Context

- The diary is a server-rendered grid (ADR 0016) with a drag script (ADR 0086) that sets itself up once when the page
  loads. Swapping the grid in place (ADR 0103's swap) would leave new visits without their drag handles.
- The planned FullCalendar never arrived, so its live updates did not either. A push channel (SignalR) would need a
  hub, connection management and a scale-out plan later, all for "something changed, look again".

## Decision

1. **A stamp of what the page draws.** `CalendarStamp.Of(board)` is the first 16 hex characters of a SHA-256 over the
   diary's own records:
   - the view, days and people;
   - each column's working hours, visits with their parts, processing gaps and held times.

   The records print their own values, so a field added to them later is covered without touching the stamp. The page
   carries it as `data-stamp`, with `data-stamp-path`, the address that gives it again for the same view, day and
   person.
2. **`GET /admin/appointments/calendar/stamp`.** It runs the same query as the page and answers the stamp as plain
   text with `Cache-Control: no-store`. The calendar's own permission and the tenant filter apply, as for the page.
3. **`diary-live.js`.** Every 30 s, while the tab is in sight, it asks for the stamp; when the tab comes back into
   sight, it asks at once. When the stamp differs, it reloads the page, but only at a calm moment:
   - nothing pointed, typed or scrolled for 5 s;
   - no visit being dragged;
   - no open dialog;
   - no field with the focus.

   Until then it looks again every 5 s. A sign-out or a network failure leaves the page as it is.
4. **A reload, not a swap.** The drag script starts fresh, the browser keeps the scroll position, and the reload
   cross-fades where the browser can (ADR 0092).

## Consequences

- One small query set per open diary every 30 s, only while it is in sight: a few requests a minute for a salon.
- Nothing to run or scale beyond the web app. A push channel can replace the 30 s look later without changing the
  page's contract: the stamp stays the question "has what I show changed?".
- The day list and "My day" do not watch yet; they can use the same pattern if the desk asks.
