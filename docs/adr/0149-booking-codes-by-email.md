# 0149. Booking codes by email, a text only when the number is somebody's; a limit for new clients

Status: Decided — owner's request; Tier 2 (auth/identity), owner merges
Date: 2026-12-24
Replaces the part of ADR 0140 that kept bookings confirmed by text. The sign-in of "My bookings" stays as decided there.

The pilot salon finds the texts too many and too dear. Booksy and Versum confirm a client by email. This is the first
step towards an account in the booking flow; "Get started" with the email first, and the way back after booking, follow.

## Decision

1. **The code goes by email.** The 6-digit code for an online booking, and for the waitlist, goes to the address on the
   form, which is then required. The number is still asked for: the salon calls it and texts reminders to it.
2. **A text only when the number is already on a card that does not carry the typed address** (including a card with no
   address). An emailed code would only prove the address, so somebody could book in another client's name. The texted
   code proves the number; the booking goes on that card and the typed address is not stored on it.
3. **A new client holds at most two upcoming visits booked online** until one visit has been. An address costs nothing, so
   this is what stops one person filling the diary. A visit has been when it is completed, or its time has passed and it
   was not cancelled or a no-show. Several services in one visit count once. The desk is never restricted.
   `BookingSettings.NewClientMaxUpcoming` holds the number per salon; 0 switches it off. No screen for it yet.
4. `Features:TextCodes` (off) sends every code by text again, as before this ADR.

The limit of 3 codes an hour counts per address for emailed codes and per number for texted ones. The verification row
records how its code went (`channel`, additive, default text for the rows that exist).

## Which card, and who is signed in

- Emailed code: the card with the proven address, else a new card. Both are signed in.
- Texted code: the card with the number, signed in, as today.
- A card with the number that appears between sending the emailed code and typing it takes the booking, but nobody is
  signed in to it.

## Consequences

- **Whoever types a number learns whether this salon has it on a card under another address**, because the code page says
  "texted" instead of "emailed". Accepted: the alternative is booking in that client's name, or a text for everyone. The
  existing request limits apply.
- A regular whose card has no email gets a text each time they book without being signed in. The salon can add the address.
- **Codes now need a working mail server.** If the mail cannot be handed over nothing is stored and the client is asked to
  try again, as for a text (ADR 0120).
- A salon that moves here with regulars but no past visits in the diary has them counted as new until their first visit.
- The app API says how a code goes (`BookingTerms.CodeSentBy`; `StartBookingResponse.CodeSentBy`, `MaskedEmail`). The app
  has email wording since ADR 0172, and hears "slotTaken" for the new limit. The latter belongs to the app's own step.

## Rollback

Set `Features:TextCodes` to `true` for texted codes, and `NewClientMaxUpcoming` to 0 for no limit. The column can stay.
