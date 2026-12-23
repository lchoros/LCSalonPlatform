# 0141. A salon footer like Versum's

Status: Decided — owner's request
Date: 2026-12-23
Issue: the owner, 2026-12-23, with a picture of studio20.versum.com: "Versum also has a footer like that".

## Decision

- A salon's public pages (services, About us, staff, privacy notice, My bookings) end with a grey footer, as on
  Versum:
  - three short columns: the salon's pages (Services, About us, Staff); My bookings, only while clients can sign in
    (ADR 0083); the privacy notice;
  - below them, the salon's name and the address of its main location (no address line while it has none);
  - last, small: "Online booking by Bookleo".
- The links come from the public menu (ADR 0108), so the header and the footer always name the same pages.
- Inside a booking (ADR 0094) nothing changes: the time and staff steps carry no footer (the owner, 2026-11-25), and
  the step that asks for the client's details keeps the one line with the privacy link (ADR 0063). A booking should not
  offer ways to wander off. The back office and the staff sign-in pages keep the one line too.
- Versum's "Terms of use" column has no equivalent yet. The salon's cancellation terms are shown during booking; a
  terms page is a separate decision.

## Why

- Clients who know Versum expect to find About us, My account and the salon's address at the bottom of the page.
- The address at the bottom of every page answers "where is it?" without opening About us.

## Consequences

- One more view component, `PublicFooter`, which reads the main location (cached by `ILocationService`) on each
  public page.
- On the salon's own pages the privacy link moves from the one line into the footer's third column: still one tap
  away, with the footer's link style. `PublicBookingPrivacyTests` now expects that markup on `/book` and `/privacy`.
- Rollback: the layout's condition; the component can stay unused.
