# 0159. Client accounts with a password

Status: Proposed — Tier 2 (client sign-in), the owner approves by merging
Date: 2026-12-28

The owner wants what clients know from other sites: an email address and a password, with a code sent to the address to
confirm the account. They decided on 2026-12-28 that the code is asked **once, when the account is made, and again for a
forgotten password, never at every sign-in** (see `docs/decisions.md`). Google sign-in follows on a branch of its own.

## Decision

- **Sign in** at `/my-bookings/password`: email, password, "Keep me signed in". The session is the one of ADR 0083 and
  ADR 0102. "My bookings", signing out and the booking's "Sign in" lead here. The emailed link (ADR 0113) stays.
- **Create account and "Forgot password?" are one flow** under two addresses: the email address, its six-digit code
  (rules of ADR 0014, new purpose `ClientAccount = 6`), then the password. The right code is worth 30 minutes, once, in
  that browser: a protected cookie (`salon.account`, this salon, `/my-bookings` only) holds the ids of the codes.
- **Whose card** (ADR 0155): the card that holds the proven address. With none, name and mobile are asked and a card is
  made. A card without a mobile is asked for one, as it cannot be signed in without (ADR 0102).
- **A mobile on another card is proven by text first**, as in a booking. Then: a number typed there by mistake moves to
  the person who proved it; a card without an address takes the proven one; a card with another address, or a second
  card with this address, is refused with a sentence that sends the client to the salon. The password is not kept
  while the text is on its way: it is typed once more.
- **Table `client_logins`**, one row per card: hash, failed tries, lock, dates. Apart from `clients`, so the hash is in no
  list, export or log. Tenant filter and forced row-level security as on every tenant table.
- **Hashing** is the one of the salon's logins (ADR 0009) through a small `IPasswordHashing`; the least length (8) and the
  lock (5 tries, 15 minutes) are the same numbers.
- **The password goes with the address.** The salon changes or removes the card's address: the row is deleted, and the
  holder of the new address chooses a password through a code. A merge moves it only when the kept card has none and
  takes that address; otherwise it is deleted. Erasing the client deletes it. The data copy says that one exists.
- Booking as a guest with just the code (ADR 0153) is unchanged.

## Threats considered

- *Who is a client here?* Before the code every page answers alike for known and unknown addresses. Signing in has one
  sentence for a wrong address, a wrong password and a lock, and checks a decoy hash when there is nothing to check. The
  sentence mentions the wait to everybody.
- *Guessing.* Ten tries a minute from one network address; five wrong tries lock the password. A try is counted before
  the password is looked at, so guesses sent at once are all counted. Somebody can lock another's password for 15
  minutes; the emailed link and "Forgot password?" still work.
- *Sending texts at the salon's cost.* The password page takes thirty posts an hour from one network address, counted
  apart from the codes: typing mistakes must not stop a neighbour's code. It opens only after an emailed code, and one
  number gets three texts an hour at most.
- *A stolen password or device.* Setting a password signs out every other device, stops the personal links and spends
  every other code of that address.
- *Reading the client's inbox* opens the account, as it already did through the emailed link (ADR 0113).
- *A stranger's number.* The address alone never opens the card of a number. A text code counts only together with the
  address it was asked for with.

## Switch and rollback

`Features:ClientPasswords`, off by default. It needs `ClientPortal` and does nothing while `TextCodes` is on. Rollback:
switch it off; clients sign in by the emailed link, as before, and the rows do nothing. The migration adds the table and
lets a code of purpose 6 have no service, so the code before this one runs on the new schema. Going down deletes the
passwords.

## Consequences

- Clients can choose a weak password of eight characters; there is no list of leaked ones.
- The account's code has an email template of its own, and an email tells the owner when an existing password was
  changed. It has no link, so nobody learns to follow one from such an email. The salon can word both. If that email
  cannot be sent, the password is changed all the same and the log says so.
