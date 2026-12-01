# 0102. Signing in on the booking's last step: a known client types nothing and gets no second code

Status: Decided — owner may veto (Tier 2: this widens a sign-in)
Date: 2026-12-01
Issue: owner's order of 2026-12-01 — "give the user the opportunity to log in or register on the last step; if he is
already signed in the contact details should be populated; I like the phone idea, but putting the name and phone
number each time if you should have an account?"

## Context

The last step of an online booking asks for first name, last name, mobile and email, then texts a code (ADR 0014).
A device that booked before gets the form prefilled from its own cookie (`salon.returning`), but the client still
reads the form, sends it and waits for a code, every visit. Separately, "My bookings" (ADR 0083) already lets a
client prove a number with a code and see their visits, in a session that ends after 30 idle minutes, lives only
under `/my-bookings`, and is of no use to the booking flow. The two halves were never joined: a salon's regular
has, in effect, an account (the client card, opened by their number) and is treated as a stranger each time.

## Decision

- **The account is the client card, and the key is the number. Still no password.** ADR 0083's reasons stand:
  salons reach clients by text, and a password is one more thing to forget. Nothing here adds a credential.
- **Registering is the first booking.** A new client fills the form once and enters the code. That code proved the
  number, so it also signs them in (`VerifyCode`). There is no separate registration form to detour through; the
  step says so in one line ("New here? Fill in your details once…").
- **The last step offers the sign-in** next to the form: "Booked with us before? Sign in". It leads to the existing
  sign-in pages with the way back in the address (`?return=`), and after the code the client lands on the same step
  with the same service, person and time.
- **A signed-in client sees no form.** The step shows "Booking as {name}", the number with its middle hidden, and
  one button, "Confirm booking" (`POST /book/{service}/confirm`). The name and number come from the card; who is
  booking comes from the client's own cookie and never from the form. No code is sent: the number was proven at
  sign-in. No verification row is written. The marketing tick is shown only while the card does not carry the
  consent. "Not you? Sign out" is beside the name.
- **"Keep me signed in on this device"** is a tick on both code pages, on unless the client unticks it, with the
  sentence "Untick this on a device you share". Ticked, the session lasts 90 days from the code with no idle limit
  and the cookie carries that date. Unticked, it is ADR 0083's session unchanged: 30 idle minutes, 12 hours, gone
  with the browser. The 90 days never slide: a regular proves the number again about four times a year.
- **The cookie is sent to two places and nowhere else**: `/my-bookings` and `/book`, as two cookies with the same
  sealed value. Not the root: the staff pages are still never sent a client's cookie. It is still not an ASP.NET
  authentication scheme and never becomes `HttpContext.User`.
- **A sign-in can now be taken back on the server.** `clients.sessions_valid_from` (new, nullable) is a cut-off: a
  session whose code was entered at or before it is over. It is set when the client signs out, so signing out ends
  the sign-in on every device, including any copy of the cookie, and when the card's number changes, because the
  number is what was proven. Erased and merged cards open nothing, as before.
- **This replaces one rule of ADR 0083.** There, any change to the card ended the session ("the card changed" stood
  in for "the number may have changed"). With a session that lasts weeks, that would sign a client out whenever
  the desk adds a note or the client ticks the marketing box. The new rule is narrower and exact: only a changed
  number, a sign-out, an erasure or a merge ends it.
- **Only a code that was right in this very request starts a session.** The code page of a booking that is already
  made answers "booked" to any post without checking a code (ADR 0014's repeat protection); that answer names no
  client, so the address alone signs nobody in. A booking made while the salon has codes switched off
  (`RequireSmsVerification` off) proves nothing and signs nobody in either.
- **The way back is never trusted.** `ClientPortalDefaults.SafeReturn` keeps only an address inside this salon's
  booking flow (`/book…`): no scheme, no host, no `//`, no `..`, no backslash, ASCII only, at most 600 characters.
  Anything else falls back to "My bookings".
- **Signing out also forgets what the device remembered** (`salon.returning`), so "Not you?" leaves an empty form
  and nothing of the person before.
- **The sign-in is checked again inside the transaction that books** (`IPublicBookingService.BookForClientAsync`),
  so a session taken back between the page and the button books nothing; the client is sent back to the step,
  which then asks as it asks anybody.
- **All of it sits behind the existing flag `Features:ClientPortal`.** Off: no offer, no tick, the cookie is not
  read, the one-button address books nothing, and the step is exactly as before.
- **The same limits as before**: the one-button post is under the `sms-code` policy (so many posts per address an
  hour), like the form it replaces; the sign-in pages keep theirs.

## Consequences

- A regular who stays signed in books in: service, time, one button. No typing, no waiting for a text.
- The salon pays for fewer texts: one code about every 90 days per regular instead of one per booking.
- Whoever holds a signed-in phone can book in that client's name, see the visits ahead and cancel them, without a
  code, for up to 90 days. That is what "an account" means on every booking app; the tick, its sentence, "Not you?"
  and sign-out-everywhere are the answer for a shared device. The owner may prefer the tick off by default, or a
  shorter time: both are one-line changes (`VerifyCodeViewModel.StaySignedIn`, `RememberedLifetime`).
- The step now reads the card for a signed-in client, so it shows a name from the salon's records. It does so only
  for a session that a code opened, and the page is `no-store`.
- A signed-in client cannot change their name or email in the flow. The desk can; a profile page is not built.
- The device prefill (`salon.returning`) still serves a client who did not stay signed in and returns weeks later.
- A booking's code page now also sets the client's cookie. Tests that count cookies after a code were written for
  the flag-off case or name the cookie they mean; none changed meaning.

## Changed tests (said plainly, because a test may not be weakened to pass)

- `PublicBookingE2ETests`: the second visit on the same phone used to show the prefilled form ("Welcome back").
  After this decision the same phone is signed in, so that part now expects "Booking as Olivia Brown", then "Not
  you?" and an empty form. The prefill itself is still proven by the integration test of ADR 0014.
- No existing ClientPortal test changed: the one that ends a session by changing the card changes its number,
  which still ends it.

## Not closed here

- **The owner's call**: the tick on by default, and 90 days.
- **The desk cannot yet sign a client out** ("my phone was stolen"). Changing the number on the card does it today;
  a button on the client card is a small follow-up, the column is already there.
- ADR 0083's open points stand (timing with a real SMS provider, limits behind a proxy, a family sharing a number).

## Rollback

Switch `Features:ClientPortal` off: the step is as it was, cookies already issued open nothing. The migration is
additive (one nullable column) and compatible with the code before it; its `Down` drops the column.

## Alternatives considered

- **Email and password accounts**: a registration form, reset emails, and a second way in to protect, for clients
  the salon knows by number. Rejected with ADR 0083's reasons.
- **Looking the client up by the number typed on the step** and filling in the name: it would show a name to
  whoever types a number (ADR 0014 rejected it for that reason).
- **One cookie on `/`**: simpler, but the browser would send a client's cookie to the staff pages.
- **A table of sessions** (one row per device, revocable one by one): more than is needed while the only actions
  are "sign out" and "the number changed"; the cut-off column gives server-side revocation without a new table.
- **Keeping ADR 0083's "any change ends it"**: random sign-outs after the desk edits a note.
