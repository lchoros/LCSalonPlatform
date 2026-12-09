# Digest — two lanes, web and app (2026-12-09)

The owner asked for the website and the MAUI app to move in parallel. Builders worked on Opus in their own worktrees
with their own test databases; the orchestrator read every diff, pushed and opened the PRs; the owner merged.

## Done (merged by the owner; `main` at 3e0fbee)
- **#170 — tier:2, owner approved — a personal link to your bookings, and past visits** (ADR 0113). The confirmation
  email carries a link that opens the client's visits without a code; 32 random bytes, only the hash stored, 90 days
  sliding, revoked when the email address or mobile number on the card changes. Behind `Features:ClientPortal`, which
  stays **off** by the owner's word. Additive migration `ClientAccessLinks`, RLS.
- **#169 — tier:0** — the phone walk waits for the tapped time before it taps Continue (a flaky browser test).
- **#171 — tier:1 — search as you type on `/book`**, counts on the category tiles and subcategory headings (ADR 0114).
- **#173 — tier:1 — search as you type on the admin lists** (clients, services, products, vouchers, the client step of
  the desk's new-appointment form; ADR 0116).
- **#175 — tier:1 — photos of the salon on About us** (up to 8, with descriptions; ADR 0117). Additive migration
  `SalonPhotos`, RLS.
- **#172 — tier:1 — the client app looked at and polished** (ADR 0115): a picture run (`--shots`), one type scale,
  the web's look, states with words. "Add another service" switched off in the app on the owner's word.
- **#174 — tier:1 — the app says what the web says** (ADR 0118), and its first run against the real booking API,
  which booked on the seeded salon and found three things on the server side (below).

## Decisions
- **Owner:** several services in one visit is off in the app as it is on the web (`SeveralServices` in the app's
  `appsettings.json`); the code is kept.
- **Owner:** the bookings link stays in emails only, and texts keep going to the log and the mail mirror. When real
  SMS arrives, the orchestrator proposes the best-experience way (a short link, so the confirmation stays one text).
- **Owner:** `Features:ClientPortal` is not switched on yet.
- **Orchestrator:** builders no longer edit `docs/PLAN.md` (every second PR conflicted on it); the lines are added
  after the merges, in a docs PR like this one.
- **Orchestrator:** the browser tests' fixture now delivers every pending outbox event, not one batch of 100 — the
  E2E database is never reset and a full batch of old events hid the new one.

## Open, waiting for the owner
- **#176 — tier:2, needs-owner — the app's service list as the web's** (ADR 0119): categories and subcategories,
  counts, pictures, price ranges. Adds three optional fields to `/api/v1/booking/services`; `highestPrice` was not in
  the brief and can be dropped.
- **#177 — tier:1 — a phone photo is made smaller in the browser before upload** (ADR 0121). Tested in Chromium
  only; Safari on an iPhone is not verified.
- **#178 — tier:1 — a code that cannot be texted leaves the client on the form** (ADR 0120). Two veto points in the
  PR: the API answers the existing `tooManyCodes` with status 503, and what "My bookings" sign-in reveals during an
  outage.

## In flight
- The app wears the salon's own button colour and handles the 503 above (ADR 0122, tier:2, on top of #176).
- Held, no PR: a service for someone with you (ADR 0112) — it needs several services, which is off.

## Still between the pilot salon and using it
- **Nothing was published today.** The live site is at the 2026-12-08 build; the next publish applies two additive
  migrations (`ClientAccessLinks`, `SalonPhotos`). It waits for the owner's word.
- **CI is red on every PR** for one known reason: the workflow builds no stylesheet, so four browser tests see a
  notice the stylesheet hides. The fix is a workflow change, which is the owner's to push.
- **The app has never run on Android or iOS**: no emulator, phone or Mac on the build machine. Android compiles.
- Real SMS and the wildcard domain (bookleo.co.uk) are owner decisions, unchanged.
