# 0106. Anti-forgery by default, and redirects that cannot leave the site

Status: Decided — owner may veto
Date: 2026-12-08
Issue: the security scan on main (CodeQL) has failed since the booking API and the client sign-in landed: ten findings,
none of them a hole that could be used, all of them places where safety rested on somebody remembering.

## Context

- **Six redirects** (`cs/web/unvalidated-url-redirection`) in the client sign-in pages and the booking's last step send
  the client to an address that started in the request: the way back to the booking step (ADR 0102). Each address
  already passes `ClientPortalDefaults.SafeReturn` or is built from a fixed `/book/{id}/details?…` prefix, so none can
  leave the salon's site. But `Redirect` itself would follow any address handed to it, so a later mistake in the
  check would be an open redirect.
- **Four POST actions** (`cs/web/missing-token-validation`) have no anti-forgery token: the three of the JSON booking
  API (ADR 0097) and the payment provider's webhook (ADR 0082). All four carry `[IgnoreAntiforgeryToken]` on purpose:
  they read no cookie and sign nobody in. Every other POST in the application carries `[ValidateAntiForgeryToken]`,
  one attribute at a time; a form added without it would be unprotected and nothing would say so.

## Decision

- **The six redirects use `LocalRedirect`.** The framework itself refuses an address that is not on this site, whatever
  the check before it let through. Nothing changes for a real address.
- **A global `AutoValidateAntiforgeryTokenAttribute` filter**, added where MVC is registered: every POST, PUT, PATCH
  and DELETE asks for the token unless its controller opts out in so many words. The existing
  `[ValidateAntiForgeryToken]` attributes stay; they say the same thing twice and cost nothing.
- **The error and the status page opt out too.** The pipeline re-executes a failed request at `/Home/Error` or
  `/Home/Status/{code}` with the method it came with (ADR 0087). With the global filter a refused POST (a page behind
  a flag that is off: 404) became a 400 on its way through the status page; three existing tests caught it. Both
  actions change nothing and carry `[IgnoreAntiforgeryToken]`.
- **Opting out is listed.** An architecture test (`AntiForgeryOptOutTests`) names the places that may carry
  `[IgnoreAntiforgeryToken]`: the booking API, the webhook and the error pages; it fails for any other controller. An
  integration test (`AntiForgeryByDefaultTests`) fails if the global filter is taken away.

## Consequences

- Nothing a client or the desk can see changes: the four actions without a token already opted out, every form
  already sent one, and the error pages answer a failed POST as they did.
- A new form that forgets the attribute is protected. A new JSON endpoint must opt out and be added to the list, which
  is one deliberate line in a test.
- The scan's own rule reads the global filter and the `LocalRedirect` calls as safe (checked against the query's
  source), so its ten findings go without a single suppression.

## Not done

- The CI workflow still builds no stylesheet, so the browser tests fail there on pages that hide things with CSS. The
  step is written but is the owner's to commit (`.github/` is Tier 2).

## Rollback

Revert the PR. No migration, no setting.