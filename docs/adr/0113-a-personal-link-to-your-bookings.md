# 0113. A personal link to your bookings

Status: Decided — owner may veto
Date: 2026-12-08
Issue: the orchestrator's brief for M3. A client opens "My bookings" (ADR 0083) only by typing their number and a
code sent by text each time, which costs a text per visit to the page and loses people who book by email. They
should reach their own bookings from a link in the messages they already receive, and ask for it again by email.
Tier 2: it changes how a client signs in (auth/identity) and adds a tenant table; owner only, never auto-merged.

## Decision

- **A personal link per client**, `/my-bookings/link/{secret}`. The secret is 32 random bytes from
  `RandomNumberGenerator`, base64url without padding (43 characters). Only its SHA-256 (64 hex characters) is stored,
  in a new tenant-owned table `client_access_links` (id UUIDv7, tenant_id, client_id, token_hash unique, kind,
  created_at, last_used_at, expires_at, revoked_at). The rules are pure, in `Salon.Core/Clients/ClientAccessLinkRules`;
  the service is `Salon.Services/ClientPortal/ClientAccessLinkService`.
- **Lifetime: 90 days from its last use**, sliding: opening a link stamps `last_used_at` and moves `expires_at` to
  now + 90 days. A **named constant** (`ClientAccessLinkRules.Lifetime`), not a setting: a salon has no reason to
  change it and a setting would be one more thing to explain. It can become a typed setting later without a migration.
- **A fresh link for every message and every request**, several live at once. Reuse is impossible by design: only the
  hash is kept, so a secret can never be written out again. Fresh links also keep each one narrow: a forwarded
  reminder leaks one link, which the client's "sign out everywhere" ends. The table grows by one row per message; a
  daily task (`ClientPortal.CleanupLinks`, 03:40 UTC) deletes links that are expired or taken back.
- **`kind`** (`InMessage`, `Asked`), a column beyond the brief's list: the limit on requests counts only the links a
  client asked for, not the ones messages carried.
- **Opening a link** goes through the hash lookup under the tenant filter, then checks that it is not revoked, not
  expired, and that its card can still sign in (has a mobile number, is not erased or merged away). A link that opens
  starts the ADR 0083 session (the same sealed cookie, **not remembered**: the browser session, 30 idle minutes or
  12 hours, because a link may be opened on a borrowed device) and `LocalRedirect`s to `/my-bookings`. Anything else
  (unknown, another salon's, expired, revoked, malformed) gets one plain 404 page, "This link no longer works", with
  "Get a new link", and no session. Every response on these addresses carries `Referrer-Policy: no-referrer`,
  `X-Robots-Tag: noindex, nofollow` and `Cache-Control: no-store`.
- **No constant-time comparison**: the secret is never compared. Its hash is looked up through a unique index, and
  timing of an index lookup on a SHA-256 of a 256-bit random value tells an attacker nothing they can use.
- **Only cards a session can hang on get a link.** ADR 0083/0102 sessions are keyed to a card with a proven number
  (the list shows every card with that number). A card with an email but no number gets no link and no line in the
  message; their "My bookings" remains the text-code sign-in, unchanged. Widening the session to email-only cards is
  a separate decision.
- **Short link in texts**: `/m/{secret}` only forwards to `/my-bookings/link/{secret}`, as `/v/{token}` does for a
  visit (ADR 0031). Emails carry the full address.
- **The message tag `{{MyBookingsUrl}}`** is allowed in the confirmation, reminder, changed and cancelled templates,
  both channels. `AppointmentNotifier` (the one place every visit message is rendered) asks for a link only when the
  wording uses the tag. When there can be none (the feature off, the card cannot sign in), the tag renders empty and,
  in an email, every line that holds it is left out. A salon's edited templates are not changed.
- **Default wording**: the confirmation and reminder emails (en-GB and pl-PL) gain one line, "All your bookings with
  us: {{MyBookingsUrl}}". **No default text gains it**: with a realistic short link (about 79 characters with the
  host) every default text would go past one 160-character segment (confirmation 149 → 244 with 20-character tags,
  reminder 95 → 190, changed 118 → 213, cancelled 129 → 224). A salon can add it to its own text.
- **Asking for the link again**: `/my-bookings/link` takes an email address or a mobile number and always answers
  "If we know you, we have sent your link…", whoever typed what. A link goes **by email only** (new message
  `ClientPortal.Link`, email only, en-GB and pl-PL) to a client of this salon who has an email address and a number,
  while email notifications are on, at most **3 asked-for links per client per hour** (silently nothing after that).
  Per address, the form shares the code request's rate limiter (`sms-code`, `PublicBooking:SmsCodeRateLimit`). No
  text is ever sent from this form: a text would let anybody spend the salon's money and pester a number.
  `/my-bookings` without a session now goes here; the text-code sign-in stays at `/my-bookings/sign-in`, reached by
  "No email? Get a code by text". The booking flow's own offer still points to the text-code page.
- **Taking links back**: "Sign out" (ADR 0102, everywhere) revokes every link of the card. A changed email address
  or mobile number on the card revokes them (the old address or number may never have been the client's, and a salon
  may put the link in its texts). Merging cards moves links to the kept
  card; erasure deletes them. The data copy does not list links: they are credentials, not facts about the person.
- **The booking's own code signs in** (point 4 of the brief): ADR 0102 already starts the session on the correct code
  in `VerifyCode`; a test now proves `/my-bookings` opens afterwards without another text. No change.
- **Past visits** on `/my-bookings`, after the upcoming ones: the last 12 months in the salon's calendar, visits
  that have started, newest first, at most 20, across every card with the number. Each shows date and time, service,
  who with, and a state in the client's words: Done (completed), Did not attend (no-show), Cancelled (by either
  side), nothing for a visit the salon has not recorded. "Book again" opens the booking flow at that service when it
  is still offered. Never shown: notes, prices, payments, other clients, other salons.
- **The feature flag** `Features:ClientPortal` covers it all: off, every new address is a 404, the tag renders
  nothing and no link row is created (`IClientPortalAvailability`, answered by Salon.Web.Framework).
- **Logs** carry link ids, client and tenant ids, kinds and outcomes: never the secret, its hash, an address, a number
  or a name.

## Threat notes

- **A forwarded or leaked message** gives its reader the client's bookings until the link expires or the client signs
  out everywhere. What they can see is the list (no notes, no prices) and the existing change and cancel pages,
  which the visit's own link already opened (ADR 0014). Mitigations: fresh link per message, 90-day sliding expiry,
  sign-out revokes all, email change revokes all, the email says "Please do not forward this email".
- **Referrer and caches**: the secret is in the path; `no-referrer`, `no-store` and `noindex` keep it out of other
  sites' logs, shared caches and search engines. The redirect to `/my-bookings` takes it out of the address bar.
- **Brute force**: 256 bits of randomness; guessing is not a threat. Malformed secrets are refused before any query.
- **Database leak**: only hashes are stored; a dump does not give working links. RLS and the tenant filter keep one
  salon's rows from another (`RowLevelSecurity.Enable` in the migration).
- **Enumeration through the request form**: the same answer and the same redirect for every input. The response
  time is not equalised: a match writes a row and hands an email to the sender, so a patient attacker could tell a
  known address from an unknown one by timing. Accepted for now (the same is true of the code request, ADR 0083); the
  per-address rate limit slows it, and the per-client hourly limit caps the emails a victim can be sent.
- **Session fixation**: the link starts a new sealed session for the link's card in this salon only; it never
  reads or extends an existing one.

## Alternatives

- **Reuse one long-lived link per client**: needs the secret stored reversibly (encrypted), and one leak lasts for
  ever. Rejected.
- **Magic link that works once**: email scanners and link previews would burn it before the client clicks; every
  visit would need a new email. Rejected.
- **Texting the link on request**: costs the salon a text per request and can be abused to send texts to anybody's
  number. Rejected; the text-code sign-in stays for clients without email.
- **Sign in with email + code**: one more typed code, the same friction this removes. Rejected.
- **Remembered sessions from a link (90 days)**: convenient, but a link opened on a borrowed phone would leave the
  bookings open there for months. Kept to the browser session; the "Stay signed in" choice stays with the code sign-in.

## Migration

`ClientAccessLinks`: additive. Creates `salon.client_access_links` with its unique hash index, an index on
(tenant_id, client_id, created_at), foreign keys to clients (cascade) and tenants (restrict), and row-level security.
Rollback: the Down migration drops the table; nothing else reads it.

## Email at booking (reported, not changed)

An email address is optional when booking online: `StartBookingValidator` (Salon.Web.Framework/Booking/Details) only
checks its shape when one is given, and the label is "Email (optional)". A client who books without one gets no
personal link by email; their messages by text carry it only if the salon puts the tag in its text wording.