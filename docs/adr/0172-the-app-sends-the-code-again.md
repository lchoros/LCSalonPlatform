# 0172. "Send again" in the app and its API

Status: Proposed - Tier 2 (client sign-in), the owner approves by merging
Date: 2026-12-28

ADR 0166 put "Didn't get it? Send again" on every web page that asks a client for a code. In the phone app a client
whose code was slow still had to go back and start again.

## Decision

- `POST /api/v1/booking/verify/{id}/again` sends one more code for a pending booking, by the rule of ADR 0166 and nothing
  else: `ICodeAttempts`, the same minute, the same three codes an hour, and the limit that asking for a code has on posts
  from one network address.
- **What came of it is an outcome, as for a typed code**, not a refusal: `sent`, `tooSoon`, `limitReached`, `ended`,
  `booked`, with the seconds until the next code and when the newest one runs out. `ApiProblem` has no room for a wait, and
  a 429 would mix up the hour's codes with too many posts from one connection. No seconds means no more codes for now.
- **`booked`** names the visit. A client whose phone lost the answer to the right code presses "Send again"; the web page
  leads them to the confirmation, and so does the app. Whoever holds the id learns it from `verify` already.
- **`start` says the wait too.** An older server sends no wait, and then the app shows no "Send again" and works as before.
- **An expired code stays on the app's code screen** where another can be asked for, as on the web. Without "Send again" it
  goes back to the times as before.
- The body is `{}`: every POST of this API takes JSON only, which a page of another site cannot send unasked.

## Threats considered

Those of ADR 0166; nothing here can be done that the web page does not let anyone do. The answers are the same for a known
and an unknown number. An id of another salon, or of a code for anything but a booking, is a 404.

## Consequences

- An app already installed reads the answers as before and skips the new field.
- The app now says "emailed" or "texted" as the server tells it (ADR 0149), and a sentence true of both where it does not.
  "Done" says a confirmation is being sent, not how: the API does not say, and it may be either (ADR 0150).

## Rollback

Revert the merge. An app that has the button gets a 404 from the older server only in the minute of the change, and goes
back to the times; after that `start` sends no wait and the button is not shown.
