# 0137. A named host for one salon

Status: Decided — owner may veto (Tier 2: tenancy)
Date: 2026-12-23
Issue: the owner, 2026-12-23: put the appointment system live on `app.bookleo.co.uk`, using the pilot's existing
database. MonsterASP has not yet accepted a wildcard address (`*.bookleo.co.uk`), so salons cannot be served on their
own subdomains there yet.

## Decision

- `Tenancy:Hosts` maps an exact host name to one salon's slug, e.g. `"app.bookleo.co.uk": "booking24"`.
  - The tenant middleware checks it **before** the base-domain rule; the name is compared without case and without the
    port.
  - A host not in the map behaves exactly as before.
- Links in texts and emails for that salon use the mapped host. Every other salon keeps `{slug}.{first base domain}`.
- The map lives only in the server's settings and is empty by default, so nothing changes locally or in tests.
- A request still cannot steer a salon by its Host header: the map comes from configuration, and the lookup goes through
  the same active-salon check and cookie-tenant check as a subdomain.

## Why

- **Two hosts, one salon.** `booking24.runasp.net` (test) and `app.bookleo.co.uk` share the pilot database and should
  show the same salon. The subdomain rule cannot do that.
  - Renaming the salon to `app` would break the test site.
  - `app` is also the name the platform's own pages will use once salon subdomains work.
- **It lasts.** The same map is how a salon could later be served on a domain of its own (`www.studio20.co.uk`), so it
  is not throw-away work.

## Consequences

- When the wildcard works, `app.bookleo.co.uk` leaves the map and becomes the platform's own site, as planned in the
  domain notes. That needs one small change to how the platform site is recognised; it is not built yet.
- A preview password for the site was considered and dropped: the owner chose to leave `app.bookleo.co.uk` public while
  nobody is signed up.
