# Digest — the back office and the staff's own login (2026-12-09, afternoon)

Follows `2026-12-09-web-and-app-lanes.md`. After the morning's merges the owner asked for the admin and staff panels to
be looked at "if there are outstanding things". A read-only audit of main found them; Opus builders built them in their
own worktrees with their own test databases; the orchestrator read every diff, pushed and opened the PRs; the owner
merged.

## Done (merged by the owner; `main` at eea89a9)
- **#176 — tier:2, owner approved — the app's service list as the web's** (ADR 0119): parent category, picture and
  highest price as three optional fields at the end of `ServiceItem` in `/api/v1/booking/services`.
- **#181 — tier:2, owner approved — the app wears the salon's button colour** (ADR 0122): `buttonColour` at the end
  of `SalonInfo`. The app also copes with the 503 of #178.
- **#185 — tier:2, owner approved — a login belongs to a person, and My day** (ADR 0125). The owner links a login
  to a staff member; the link is read on every request, never kept in the cookie. `/admin/my-day` shows that person
  their own visits. Additive migration `StaffMemberLoginLink` (one unique index).
- **#177 — tier:1** — a phone photo is made smaller in the browser before upload (ADR 0121).
- **#178 — tier:1** — a code that cannot be texted leaves the client on the form (ADR 0120).
- **#182 — tier:1** — a salon photo's description corrected in place; Remove asks first (ADR 0117, follow-up).
- **#183 — tier:1** — the back office asks before it removes (ADR 0123).
- **#184 — tier:1** — the clients list has pages, a real last visit and a recent-visit order (ADR 0124).
- **#186 — tier:1** — no dead ends for staff and receptionist logins (ADR 0084, follow-up).
- **#179, #180 — tier:0** — plan lines and the morning's digest.

## Decisions
- **Owner:** My day shows the client's **full name** to the person treating them, on their own visits only. No
  phone, email, notes or prices.
- **Owner:** a linked Staff login lands on the **dashboard** after signing in, as every login does, not on My day.
- **Owner, "do what's best":** whether recording the return of a deposit should ask first. **Orchestrator:** it
  should — the ledger is append-only and a return recorded by mistake cannot be taken back. It is a payments page, so
  the change comes as its own tier:2 PR for the owner.
- **Orchestrator:** a question is asked only where what is lost cannot be put back with one tap (ADR 0123). Taking a
  product off a bill at the till, hiding a category and retiring a payment method stay one tap.
- **Orchestrator:** the counts on the admin tiles (#187) are taken from the rows the list already reads, not from a
  second database query, so a tile can never disagree with its list.

## Open, waiting for the owner
- **#187 — tier:1 — counts on the admin tiles; a kept time let go from the calendar** (ADR 0126). Brought up to date
  with main after #183; the card now uses the day list's own question wording. It changes the voucher list's counting
  in `GiftVoucherService` (the list only, nothing that moves money).
- **#189 — tier:2, needs-owner — recording the return of a deposit asks first** (ADR 0123, follow-up). The view only;
  nothing that writes to the ledger changed.
- **#190 — tier:0** — three browser walks fixed for runs late in the afternoon (below).
- **#191 — tier:1 — the client app follows the phone's light or dark setting** (ADR 0127). App only.
- **Tier:2, needs-owner — every login lands on the dashboard** (ADR 0125, changed by the owner). #185 sent a linked
  Staff login to My day after signing in; the owner chose the dashboard, with My day one tap away in the menu.

## In flight
- Nothing.
- Held, no PR: a service for someone with you (ADR 0112) — it needs several services, which is off.

## Seen on the way
- One browser test (`CodeNotSentE2ETests`, from #178) timed out once in a full run while other suites were running on
  the same machine; it passed alone and in the next full run. Cause not proven.
- Three browser walks (`CalendarE2ETests` at a desk, `DesktopBookingE2ETests`, `SeveralServicesE2ETests`) fail on
  main when run after about 15:00: each took the first free time of the day shown first, which is near closing by
  then, and the next step had no room. #190 makes them pick a day with room; no assertion was loosened. Two product
  questions came out of it and are not decided: a calendar block dropped below the last hour gets no message, and the
  booking page opens on today even when today has no times left.

## Still between the pilot salon and using it
- **Nothing was published today.** The live site is at the 2026-12-08 build. The next publish applies three additive
  migrations (`ClientAccessLinks`, `SalonPhotos`, `StaffMemberLoginLink`) and waits for the owner's word.
- **CI is red on every PR** for the one known reason (no stylesheet step in the workflow); the fix is the owner's to
  push.
- **The app has never run on Android or iOS**: no emulator, phone or Mac on the build machine. Android compiles.
- Not built from the audit: dark mode per signed-in person, time off in the calendar feed, own commission or a
  time-off request on My day, a weekly summary.
