# Digest 2026-12-28: client accounts, money at the till, and codes

## Merged by the owner
Tier 2:
- **#238** a booking goes on the right person's card (ADR 0155)
- **#240** merged cards are erased, copied and waitlisted as one client (ADR 0158)
- **#242** a used deposit stays, and a voucher cannot overpay a visit (ADR 0156)
- **#245** one page for somebody who leaves the team (ADR 0162)
- **#247** a no-show asks first and can be undone the same day (ADR 0161)
- **#248, #249** sign in with an email address and a password, with emails of its own (ADR 0159)
- **#252, #254** continue with Google, and the privacy notice that says so (ADR 0163)
- **#253** limits count the visitor, not Cloudflare (ADR 0164)
- **#256, #258** one bill at a time; a paid visit stays paid (ADR 0165)
- **#257** invite a team member by email (ADR 0148)

Tier 0 and 1: #239, #241, #243, #244 (ADR 0160), #246, #251, #255.

## Merged with this page or just before it
- **#259** (tier:1) a visit can be changed further ahead (ADR 0167)
- **#260** (tier:0) the products test finds its own product
- **#261** (tier:2) "Send again" for codes (ADR 0166)

## Decisions the owner made
All in `docs/decisions.md`. New today: clients have a normal account (password or Google) and the emailed code is asked
once; the desk may book at short notice; a no-show asks first; one page for a leaver.

## Found and worth knowing
- Two tills could take £25 for a £20 visit, and a cancellation at the moment of the checkout could undo a paid visit.
  Both are fixed; visits already written that way are not repaired.
- The day row's random test failure was real: the tiles' width was animated while the script measured them (#251).
- The security scan on `main` is red. It runs only after a merge, and its findings so far are false alarms: enum names
  and a test helper's name read as private data, and four endpoints that opt out of the form token on purpose.
  Making it useful again changes the workflow, which is the owner's.

## Blocked or waiting for the owner
- The live site has everything up to #247 except #240. Publishing the rest needs the owner's word and applies the
  `ClientLogins` migration.
- Switching on `Features:ClientPasswords` and `Features:ClientGoogle`. Google needs its settings on the server and a public privacy page first.

## Next
Giving money back for a paid visit; sign-up that proves the email address; a client's own deposit shown before booking.
