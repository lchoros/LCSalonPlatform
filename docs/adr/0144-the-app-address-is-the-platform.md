# 0144. app.bookleo.co.uk is the platform's address

Status: Decided — owner may veto (2026-12-23), Tier 2 (tenancy: which address is which salon)
Date: 2026-12-23
Issue: the owner, 2026-12-23: "app.bookleo.co.uk … will hold something later yes?"

## Context

- bookleo.co.uk is the product's website (Umbraco, its own server). The app serves the salons on their subdomains
  (studio20.bookleo.co.uk) and has pages of its own that belong to no salon: sign in to your salon (ADR 0138),
  sign-up (ADR 0075), the platform's home page (ADR 0139) and the jobs dashboard (ADR 0143).
- Those pages answer only where no salon is found. The parser gave no salon for the base domain itself and for
  `www.`; anything else in front of the base domain was a salon's name. So app.bookleo.co.uk was read as a salon
  called "app", which cannot exist (reserved in `TenantSlugRules`), and every address on it was a 404.

## Decision

- `app.` in front of a base domain is the platform, as `www.` already was. No new setting: the name is reserved, so
  no salon can be lost by it, and it works the same on every base domain (app.localhost in development).
- A host named in the host map (ADR 0137) is still checked first, so a server that maps `app.…` to one salon keeps
  doing so.

## Consequences

- After the next deploy, app.bookleo.co.uk shows the platform's page with "Sign in to your salon", `/signin` finds a
  salon's login, and `/ops/jobs` answers there once its settings are set.
- Rollback: revert the parser change; app.bookleo.co.uk returns to 404.
