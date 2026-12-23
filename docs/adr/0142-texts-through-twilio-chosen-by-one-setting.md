# 0142. Texts through Twilio, chosen by one setting

Status: Decided — owner's choice (2026-12-23), Tier 2 (a real SMS sender)
Date: 2026-12-23
Issue: the owner, 2026-12-23: "twilio will be fine for now", "as it will be interface we should be able to easy switch later".

## Context

- Live has no real text provider. The log provider (ADR 0078) writes every text to the log and emails a copy to the
  owner, so a client booking on studio20.bookleo.co.uk never receives their 6-digit code and cannot finish an online
  booking.
- The owner compared UK prices: Twilio about 4.4p a text, Text Global from 2.3p, The SMS Works 3.1–4.4p. He chose
  Twilio for now and wants switching later to be easy.
- He opened a Twilio trial: it texts only verified numbers and has free credit. Real clients need the paid account
  (a top-up, and a UK number or the sender name "Bookleo").

## Decision

- A new plugin, `Salon.Plugin.Sms.Twilio`, sends a text with one form POST to Twilio's Messages API
  (`/2010-04-01/Accounts/{AccountSid}/Messages.json`), signed with an **API key** (Basic `ApiKeySid:ApiKeySecret`). An
  API key can be revoked on its own and cannot manage the account; the auth token is never used.
- No Twilio SDK and no new package: the framework's `HttpClient`, one per app, 10-second timeout, connections renewed
  every 5 minutes.
- **One setting picks the provider:** `Sms:Provider`, the system name of an installed SMS plugin. Each SMS plugin
  registers its sender under its own name (a keyed service); `ISmsSender` is whichever the setting names. The default
  stays `Sms.Log`, so nothing changes on any server until its settings say `Sms.Twilio`. A name no plugin has fails the
  first text with the setting named.
- Settings, only in the server's own settings file, never in the repository:

  ```json
  "Sms": { "Provider": "Sms.Twilio" },
  "Twilio": { "AccountSid": "AC…", "ApiKeySid": "SK…", "ApiKeySecret": "…", "From": "+44…" }
  ```

  A half-filled section fails the first text and names the empty settings; nothing is sent.
- **What is logged:** Twilio's id for the message, or the HTTP status and Twilio's error code. Never the number, the
  text (it holds the code) or the key. Twilio's own error message names the number, so it is not kept either.
- A refusal is a `TwilioSendException`. Callers already handle a provider that fails: a verification code becomes
  "try again" for the client and nothing is stored (ADR 0120); a reminder is retried by its job.

## Why

- Switching provider later (Text Global, The SMS Works, SMSAPI for Poland) is a new plugin plus one setting, with no
  change to booking, reminders or the waitlist.
- Calling the REST API directly keeps one small class instead of a large SDK, and adds no dependency to review.

## Consequences

- Texts sent through Twilio cost money, per segment of 160 plain characters. Messages stay plain: Polish letters,
  "•" or emoji cut a segment to 70 characters.
- On a trial account Twilio refuses unverified numbers (error 21608); the client sees "try again". Live should move
  to Twilio only once the account is paid, or only for testing with the owner's own phone.
- The plugin is always loaded, like Stripe (ADR 0082), and is inert while another provider is chosen.
- Rollback: set `Sms:Provider` back to `Sms.Log` (or remove it). No data changes.
