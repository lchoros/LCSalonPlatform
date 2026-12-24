# 0153. "Get started": a booking asks for the email address first

Status: Proposed — Tier 2 (client sign-in), the owner approves by merging
Date: 2026-12-24

A client filled in the whole form before the code (ADR 0149), and one who had booked before had to notice a separate
"Sign in" beside it. The owner asked for what clients know from other booking sites: an email address, a code, and next
time one button.

## Decision

- After the time is chosen, a client who is not signed in lands on `/book/{service}/start`: the email address, then the
  six-digit code sent to it. The rules are those of every code: ten minutes, five attempts, three codes an hour.
- The address is on a card: the client is signed in (ADR 0102), returns to the step and only confirms.
- It is not: the address counts as proven for 30 minutes, in a protected cookie (`salon.email`, this salon, `/book`
  only). The form shows it and asks for name and mobile. Booking then needs no second code, and signs the client in.
- The mobile typed is on another client's card: a code is texted to it, as in ADR 0149. A proven address alone never opens
  the card of a number. When both are proven and that card has no address, it gets this one, so no text is needed again.
- The answer before the code is the same for a known and an unknown address.
- The code is a row of `phone_verifications` with a new purpose, `BookingEmail = 4`. No migration. Such a row holds the
  address and no number; erasing a client (ADR 0058) now also removes rows by address.

## Switch

`Features:GetStarted`, off by default. It needs `ClientPortal`, and does nothing while `TextCodes` is on or where the
salon has switched codes off. The booking API of the app is unchanged.

## Consequences

- A new client gets one code, before the form instead of after it. A known client never sees the form.
- The person reading an address's inbox can sign in as that client. That was already so with the emailed link (ADR 0113).
- A card with an address and no number cannot be signed in, so that client sees the form each time.
- Google sign-in can later join the first page: it proves an address too.

## Rollback

Switch the flag off: the form comes first again, as in ADR 0149. Rows already made are deleted within a day.