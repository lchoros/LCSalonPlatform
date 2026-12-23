# 0139. A salon's address opens on its services

Status: Decided — owner's request
Date: 2026-12-23
Issue: the owner, 2026-12-23, comparing with studio20.versum.com: "I would like services same as Versum, it loads
services first".

## Decision

- A salon's own address (`/` on `studio20.bookleo.co.uk`) redirects to `/book`, the service list. Each service there has
  its price, its length and a Book button, with categories and a search.
- The redirect is not permanent (302), like `/services` (ADR 0094), so the choice can be taken back.
- The old landing page (salon name, one line, a Book button, the address card) is gone. The address and phone number
  stay on About us and on every page after a booking.
- The platform's own address keeps Bookleo's page.

## Why

- Clients come to book. The landing page added a tap before they saw anything to book, and clients who know Versum
  expect the services first.
- `/book` already is the price list (ADR 0094), so no new page is needed.

## Consequences

- The `PublicHomeBottom` widget zone now shows only on the platform's page. No plugin uses it today.
