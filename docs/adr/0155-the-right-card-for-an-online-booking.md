# 0155. The right card for an online booking

Status: Proposed — Tier 2 (client sign-in), the owner approves by merging
Date: 2026-12-28
Refines "Which card, and who is signed in" of ADR 0149.

Since codes go by email (ADR 0149), a mobile typed on the form is stored without anybody having proven it. Two faults
followed, both reproduced by tests:

1. Olivia mistypes her mobile and it is Ben's. When Ben books, the code texted to him was right for "the card with this
   number": he was signed in to Olivia's card, and his visit went on it.
2. Olivia's daughter books with the family's address. The visit went on Olivia's card and the daughter's name and number
   were dropped.

## Decision

- `clients.phone_unproven` marks a number that was only typed online. A texted code, or the salon entering another number,
  clears it. Cards that exist count as proven, as before.
- **A text proves a number that is unproven on a card with another full name:** it was typed there by mistake. It leaves
  that card, and the person who proved it gets a card of their own. With the same name it is the same person.
- **A number the salon entered or a text proved stays on its card**, whatever name is typed (a short name, a family phone).
- **An emailed code proves an address on a card, but neither the first name nor the number agrees:** somebody else shares
  the address. They get their own card, with their name and number and no address, which stays with its holder.
- The same person typing a new number replaces an unproven or missing one, never a proven one.
- With "Get started" (ADR 0153) a proven address can carry several bookings for a while, so somebody else sharing it is
  texted a code. Otherwise one address could pass the limit for new clients. The address was proven, so this tells no stranger.
- An unproven number is never texted a personal link (ADR 0113) and is no way in to "My bookings" by text (ADR 0083).
- The waitlist and the booking now find or make the card in one place, `IOnlineClientCards`.

## Consequences

- A person who mistyped the number is left with an address and no number. Booking again puts it right.
- A second card is possible where one would do: a nickname with a new number on a known address, or a married name on an
  unproven number. The salon can merge them (ADR 0017). A wrong merge would show a stranger's visits, so this side is safer.
- **Accepted:** a family member booked on a shared address has an unproven number and no address. Their link to change
  or cancel (ADR 0154) can only be proven by a text to that number, so if it was mistyped, its owner could open that visit.
- Somebody who signs in with a shared address is signed in as the person whose card holds it, as before.
- An emailed code can now book for several names on one address, up to three codes an hour. Making up addresses already
  allowed more than that.

## Migration and rollback

One additive column, default false. Reverting the merge leaves it unused; it can stay.
