# 0148. A team member chooses their own password from an emailed link

Status: Proposed - Tier 2, the owner merges
Date: 2026-12-28

An owner who added a login had to make up a password and hand it over (ADR 0076). So the owner knew it, and it often
stayed.

## Decision

- **The starting password may be left empty.** The person is then emailed a link that works once, for seven days, and
  opens the page of ADR 0145 to choose their own password. A typed starting password works as before and sends nothing.
- **Same table, same rules.** The link is a `staff_login_links` row with purpose `Invitation`: 32 random bytes, only the
  SHA-256 stored, found through the salon's filter. No migration.
- Until then the login has a random password that nobody is told. A sign-in with it fails like any wrong password.
- **The link is dead** once it was used, expired or replaced by a newer one, and once the login:
  - was signed in to;
  - was turned off, also when it is turned on again;
  - got a password another way: from the owner, from the person, or through a reset link.
- For that, setting a password or turning a login off now spends **every** open link of that login, in the same save.
  This also closes a reset link that was still open after the password had been changed another way.
- **Asking for a reset leaves the invitation alone**, so a stranger who types the address cannot take it back.
- **The team page** says who was invited and until when, and whose link expired. "Send again", or "Email a link" for a
  login with a starting password, is there for every login that is on and was never used. Owner only.
- **At most three an hour** for each login. The owner is told, and the last link keeps working.
- **The email goes after the login is saved.** If it cannot be sent, the login stays, the unsent link is deleted, an
  earlier one keeps working and the owner is told. The log gets the kind of failure only, because a mail server's answer
  often repeats the address.

## Consequences

- An expired invitation can also be replaced by the person, with "Forgot password?" on the sign-in page. Both prove the
  same thing: they can read that inbox.
- The limit is for each login, not for each salon: an owner who adds many logins sends many emails. If that is ever
  abused, a limit for each salon belongs in `StaffInvitationService`.

## Rollback

Revert the merge. Open invitations then open nothing, and those people use "Forgot password?" or get a password from the
owner. No data changes shape.
