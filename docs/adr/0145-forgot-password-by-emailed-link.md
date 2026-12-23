# 0145. "Forgot password?" by an emailed link

Status: Decided — owner asked for it (2026-12-23: "we want all these as well"), Tier 2 (auth)
Date: 2026-12-23

## Context

- Staff sign in at their salon's own address, `/account/login` (ADR 0009). A person who forgets their password can
  only ask the owner to set a new one (ADR 0076); an owner who forgets theirs has no way back at all.
- Clients already get a personal link by email (ADR 0113): a random secret, only its hash stored, a lifetime. The same
  shape fits a staff reset, with a much shorter life and one use.
- Staff invitations by email come next and will use the same table.

## Decision

- **"Forgot password?"** under the sign-in form opens `/account/forgot-password` on the salon's address. The person
  types their email; the answer is always the same: "If that email signs in here, we have sent a link." It never says
  whether a login exists.
- **The link.** For an active login with that email in this salon:
  - a link to `/account/reset-password?token=…` on the salon's address;
  - the secret is 32 random bytes (base64url);
  - only its SHA-256 is stored, in a new table `staff_login_links` (tenant, login, hash, purpose, created, expires,
    used);
  - it lives **1 hour** and works **once**.

  A new request takes back that person's earlier unused reset links. At most **3 links per login per hour**; more
  requests get the same answer and send nothing.
- **Opening the link** shows a form for the new password (8 or more characters, typed twice). Opening it uses nothing:
  a mail scanner that follows the link cannot spend it. Only the form's POST does, and it checks the link again.
- **Setting the password:**
  - marks the link used;
  - clears a lockout (failed count and lock end);
  - rotates the security stamp, which signs the person out on every device (ADR 0009).

  Then the sign-in page says the password was changed. It does not sign them in: the next step is the ordinary
  sign-in, with its own limits.
- **Limits and privacy.**
  - Both POSTs are limited per address like the sign-in form.
  - The pages send `Referrer-Policy: no-referrer` and `Cache-Control: no-store`.
  - Logs carry ids, never the email or the secret.
- **Language.** The email is in the salon's language, from resource keys (en-GB and pl-PL). It is a security message,
  not a salon's editable template.
- **Inactive logins** get no email.

## Consequences

- An owner who forgets their password gets back in without the developer.
- Email must work on the server; if sending fails, the page still gives the same answer and the failure is logged.
- New table, additive migration. Rollback: drop the link from the sign-in page; the table can stay.
