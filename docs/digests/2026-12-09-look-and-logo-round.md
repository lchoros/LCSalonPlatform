# Digest 2026-12-09 (evening): look, logo and the app's dark page

## Merged by the owner
- **#187 — tier:1** — counts on the admin tiles, letting a kept time go from the calendar (ADR 0126).
- **#188 — tier:0** — plan lines and the afternoon digest.
- **#189 — tier:2** — returning a deposit asks first (ADR 0123 follow-up).
- **#190 — tier:0** — three browser walks hold after 15:00.
- **#191 — tier:1** — the app follows the phone's light or dark setting (ADR 0127), with the service list's text sizes (ADR 0134).
- **#192 — tier:2** — every login lands on the dashboard (ADR 0125, the owner's decision).
- **#193 — tier:1** — whole days in the row of days on the web (ADR 0130).
- **#194 — tier:2** — each person picks light or dark for their own back office (ADR 0128).
- **#195 — tier:1** — service tiles with a tint (ADR 0133).
- **#196 — tier:1** — a salon's own logo (ADR 0132).

## Decisions the owner made today
- Clients on the website always see a light page; the app follows the phone; each person in the back office picks for themselves.
- Dark is purple throughout: matt, no blue, not black. No green beside the purple in the app.
- The light look keeps its purple everywhere. Green buttons by default and many-coloured service tiles were tried and withdrawn.
- The app's row of days stays as it was (four to five days, a part of the next one showing).
- The website and the app may behave differently where one needs it.

## Numbers not used
- ADR 0129 (whole days in the app) was written and reverted with the change. ADR 0131 was never written.
- Branch `agent/m3-133-green-by-default` is abandoned and unpushed; it must not be merged.

## Still open
- The back office in dark has not been looked at on reports, services, products, staff, checkout, imports, the guide, the waitlist, the visit card and consultation forms.
- In the app's light theme a chosen category chip (pale wash) and a chosen day (full fill) differ. Left as it is.
- The logo does not yet show in the back office menu, emails, receipts or the apps.
- **Nothing was published today.** The next publish applies five additive migrations (`ClientAccessLinks`, `SalonPhotos`, `StaffMemberLoginLink`, `UserLook`, `SalonLogos`) and waits for the owner's word.
- The app has never run on Android or iOS.
