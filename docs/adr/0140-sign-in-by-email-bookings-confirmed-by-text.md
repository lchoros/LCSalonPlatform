# 0140. Sign in by email; bookings stay confirmed by text

Status: Decided — owner's request; Tier 2 (auth/identity), owner merges
Date: 2026-12-23
Issue: the owner, 2026-12-23. First: "allow normal customers to sign in by email, as on Versum, why spend on texts".
Then, after seeing the cost per text: "let's keep SMS for booking the appointment … it is not sign-in, it just
confirms the appointment, otherwise someone could use fake emails and book 20 appointments if there are no deposits
… but have a sign-in option as well".

## Decision

- **A booking is still confirmed by a 6-digit code sent by text** (ADR 0014), and so is joining the waitlist. A mobile
  number is much harder to invent than an email address, so the text code keeps out fake bookings when the salon takes
  no deposit. Nothing changes on that path.
- **Signing in is by email.** On the booking's last step, "Sign in" leads to the page that emails the personal link
  (ADR 0113), with the step as the way back. The link signs the client in and brings them back to that step, so they
  book with one button: no form and no code.
  - The way back is held to this salon's booking flow (`ClientPortalDefaults.SafeReturn`) three times: on the page,
    before the link is made, and when the link is opened. Anything else is dropped and the link goes to My bookings as
    before.
  - The link page says the link brings the client back to the booking and offers "Back to your booking".
- **The text-code sign-in (ADR 0083) is closed** by a new platform flag, `Features:TextSignIn`, off by default. Its
  pages answer 404 and its links are hidden. A text costs money each time, and a client could sign in many times a day.
  Its code stays, for a salon that wants it.
- A changed email address on a card ends the sign-ins on that card (`SessionsValidFrom`), as a changed number already
  did: the link proved the old address.

## Why the email link and not a new email code

- The link exists, is tested and is limited (three links an hour per card, the same answer whoever typed what, emailed
  only to an address already on a card). Only the way back is new.
- A signed-in client is always an existing card whose number an earlier text code proved, so signing in by email
  does not open the door to fake bookings.

## Consequences

- Sign-in still needs `Features:ClientPortal`, which is off on app.bookleo.co.uk. Turning it on is the owner's call.
- **Live needs a real email sender** for links to arrive (no SMTP is configured there today); the provider is the
  owner's decision. Texts on live also still go to the log-only provider.
- A client without an email on their card cannot sign in while text sign-in is closed. They book as before, with the
  text code.
- Passwords (Versum's way) can come later, on top of this, if the owner wants them.
- An email-code channel for bookings was built first and parked when the owner chose text confirmation (branch
  `agent/m3-152-booking-code-by-email`, not merged).

## Rollback

Set `Features:TextSignIn` to `true`: the text-code sign-in reopens and "Sign in" leads to it again. A link without a way
back behaves as before.
