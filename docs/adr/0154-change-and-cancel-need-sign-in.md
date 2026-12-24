# 0154. Changing or cancelling a booking needs the client to be signed in

Status: Proposed — Tier 2 (client sign-in), the owner approves by merging
Date: 2026-12-24

The link in a confirmation was the only credential for a visit (ADR 0014, ADR 0021): whoever had it, by a forwarded
message or a shared screen, could cancel with one tap. The owner asked that a client be signed in first.

## Decision

- `/book/cancel/{token}` and `/book/change/{token}`, GET and POST, open only for the client whose visit it is. The link
  now says *which* visit; the sign-in (ADR 0102) says *who*.
- Anybody else is sent to `/book/mine/{token}`. It shows nothing about the visit but where the code would go, masked:
  the email address on the visit's card, or its number by text when there is no address (or while `TextCodes` is on).
  Nothing is typed. The code goes only when the button is pressed, so a mail scanner opening links sends nothing.
- The right code signs that client in and returns them to the page they came for. The rules are those of every code: ten
  minutes, five attempts, three codes an hour to one contact.
- "Their visit" means: on the card they are signed in as, or on a card with the same number (as "My bookings", ADR 0083).
  Signed in as somebody else: the page says so and offers the code for this visit.
- A card with neither address nor number cannot prove anything: the page says to contact the salon.
- A visit that is over or cancelled is said to be so, without a code and without its details.
- The code belongs to one visit and one contact. If the visit's card no longer has that contact when it is typed, it
  opens nothing.
- These pages are not cached and send no referrer.

## Without `Features:ClientPortal`

There is no sign-in to ask for, so the link works as before. The flag is on at app.bookleo.co.uk.

## Consequences

- A link in a message already sent keeps working; it asks for the code the first time on each device.
- A client who booked on this device and is still signed in notices nothing.
- A wrong address typed at the desk sends the code to the wrong inbox, as it did the link; the salon corrects the card.
- The code is a row of `phone_verifications` with a new purpose, `VisitOwner = 5`, carrying the visit. No migration;
  erasing a client (ADR 0058) already removes rows by visit, number and address.

## Rollback

Revert the merge. No data changes shape.