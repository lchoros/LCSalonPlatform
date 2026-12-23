# 0143. A jobs dashboard for the platform's operator

Status: Decided — owner may veto (2026-12-23), Tier 2 (access to every salon's job data)
Date: 2026-12-23
Issue: the owner, 2026-12-23: "I want be able to track queue easy".

## Context

- Hangfire already runs every background job (ADR 0005): the outbox every minute (booking, change and cancellation
  texts and emails, waitlist offers; ADR 0007), reminders, clean-ups. A job that gives up emails the developer
  (ADR 0093). There was no way to look at the queue itself.
- Hangfire ships its own dashboard. It lists jobs of every salon, with their arguments and error messages, so it is
  for whoever runs the platform, never for a salon.
- The platform's operator is not a member of any salon's staff, so the staff login (one salon per login, ADR 0009)
  cannot say who they are.

## Decision

- Hangfire's dashboard at **`/ops/jobs`**, titled "Bookleo jobs".
- **Only on the platform's address** (app.bookleo.co.uk). On a salon's address it is a plain 404, even with the right
  password.
- **The browser asks for a name and password** (HTTP Basic, realm "Bookleo operations"), compared with `Ops:Username`
  and `Ops:Password` from the server's own settings file, never the repository. Compared in constant time; both are
  always compared.
- **No settings, no dashboard:** without a name, or with a password shorter than 16 characters, `/ops/jobs` is a 404.
  The length makes guessing over the network hopeless, so the page needs no lockout of its own. HTTPS is enforced
  site-wide, so the password never travels in clear.
- **Read-only:** it shows queues, schedules, runs, failures and recurring jobs, with no buttons that run, retry or
  delete a job. Changing jobs stays a code change.
- `Cache-Control: no-store` and `X-Robots-Tag: noindex` on every answer.

## Why

- Hangfire's own pages answer the question with no code of ours to keep up.
- A name and password in the settings are the smallest safe gate for one operator. A role in the staff login would
  mean a login that belongs to no salon, which ADR 0009 does not have.

## Consequences

- To use it on live, the owner adds `"Ops": { "Username": "…", "Password": "…" }` (16+ characters) to the server's
  settings file. Until then `/ops/jobs` stays a 404.
- Texts and emails travel in the outbox (ADR 0007), not as Hangfire jobs, so the dashboard alone shows only the
  outbox job's runs. Its first page therefore also shows three numbers from the outbox table: **waiting** (not tried
  yet), **retrying** (failed, booked for another try) and **given up** (failed on the last of `Outbox:MaxAttempts`;
  nobody will send them now). Given up is red when above zero. Counted once per page, from the platform's whole
  outbox (it belongs to no salon).
- Rollback: remove the `Ops` section; the page is gone. No data changes.
