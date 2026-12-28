# 0162. One page for somebody who leaves the team

Status: Proposed — Tier 2 (logins), owner's request (2026-12-28), the owner approves by merging
Date: 2026-12-28

Making a team member inactive was a tick on their form. Their login kept working and nobody was told about the visits
still booked with them.

## Decision

- Unticking "Still works here" saves the other details and opens `/admin/staff/{id}/leaving`. The person stays active
  until that page is confirmed. It is the only way to make somebody inactive.
- The page shows their login (name, role, on or off) and their coming visits: active and not ended, in the salon's
  time, the first 20 and the full count. Each opens its card, where it can be moved or cancelled.
- **Visits are never cancelled or moved for the salon.** It may confirm with visits left. The person's page then keeps
  a warning until no visit is left and the login is off.
- **The login** is switched off in the same transaction, ticked by default. The rules are those of the team page
  (ADR 0076, ADR 0125): signed out everywhere, the login lets go of the person, the last active owner stays on. That
  last rule now lives in one place, `OwnerLoginRules`, which both pages use.
- Only `Settings.Manage` (the owner) may switch it off. A manager may confirm that somebody leaves, sees that the login
  is still on and reads who can switch it off. A login posted by a manager is refused, and nothing else is done.
- The owner's own login is offered but not ticked.
- The form names the login it showed. If the link changed meanwhile, nothing is done and the page says so.
- Clients on the waiting list who asked for this person are counted, with a link to the list. Their entries stay.

## What already followed from being inactive

Checked, not changed: online booking, the app, the team page and the desk's booking form leave the person out; a freed
time of theirs is offered to nobody; their calendar address (ADR 0038) answers "not found".

## Consequences

- No migration. Two services booked as one visit count as two, as in the diary: each part moves on its own.
- Somebody who comes back is ticked active again. A login switched off here is not switched on or linked again by that,
  but a calendar address that was on works again.

## Rollback

Revert the merge. No data changes shape.
