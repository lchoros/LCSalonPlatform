# 0169. Starting a salon proves the email address first

Status: Proposed - Tier 2 (identity), the owner approves by merging
Date: 2026-12-28

Public sign-up (ADR 0075) made a salon and its owner's login for any email address somebody typed, and its form had no
limit of its own. That had to change before `Features:SignUp` is ever on in public. The flag stays off.

## Decision

- **Step 1, `/signup`**, asks for the email address only and emails a link. Nothing is created.
- **Step 2, `/signup/salon?token=...`**, is the form of ADR 0075. The address is shown and cannot be changed; the form does
  not send it, and an address added to the post is ignored. The link is checked again when the form is sent.
- **The link is a sealed note, not a row.** It holds the address and an end one hour away, protected with the site's own
  keys (Data Protection) under a purpose of its own. No table, no migration, and no password kept before the salon exists.
- **Why not the table of ADR 0145 and ADR 0148?** Those links belong to a login in a salon, must be taken back and must
  work once, because they change a password. Here there is no salon and no login, and the link opens only an empty form.
- **A second use.** The link works until its hour is over. With another web address it makes another salon: a chain may
  own two. The same form sent twice makes one: when the web address was taken within the last hour by a salon whose owner
  has this proven address, the answer is that salon's "ready" page. Any other taken address is "taken", as before.
- **The answer to step 1 is the same for every address.** The code never looks for a login, so there is nothing to tell,
  in words or in time. An address that already owns a salon may start another. A mail server that is down gives the same
  answer; the log says so.
- **A wrong, changed or expired link** gets one plain page with "Ask for a new link".
- **The email** is Bookleo's, not a salon's, in the language of the page it was asked on. It holds nothing a visitor typed.
- **Privacy.** As in ADR 0145: `no-store` and `no-referrer` on the pages with the link, and neither the link nor the
  address in the application's log.

## Limits

- One network address: 10 links and 30 forms an hour, counted apart (`Auth:SignUpLinkRateLimit`,
  `Auth:SignUpFormRateLimit`).
- One inbox: 3 links an hour, whoever asks. The page says that this limit exists, not when it was reached.

## What this does not do

- The count for one inbox is in the server's memory, under a keyed hash. A restart forgets it, a second server would count
  for itself, and `name+1@` counts as another address. A stranger can use up somebody's three links for an hour.
- An answer without an email is quicker. It tells that this address was asked for three times lately, never that it has
  a login.
- The link cannot be taken back within its hour, and asking for a new one does not end the old one. Whoever reads that
  inbox can use it, as with a forgotten password.
- If the site loses its Data Protection keys, open links stop working, as sign-in cookies do. The person asks again.
- The link is in the address of the page, as in ADR 0145: a web server or proxy that logs whole addresses would log it.
- A form sent again with another password within the hour answers "ready", but the first password is the one that counts.
  "Forgot password?" helps.

## Rollback

Revert the merge, or leave the flag off. Nothing is stored.
