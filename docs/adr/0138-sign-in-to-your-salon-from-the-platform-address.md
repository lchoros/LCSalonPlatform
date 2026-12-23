# 0138. Sign in to your salon from the platform's address

Status: Decided — owner may veto (Tier 2: auth)
Date: 2026-12-23
Issue: the owner, 2026-12-23, once `studio20.bookleo.co.uk` was live: `app.bookleo.co.uk` becomes Bookleo's own address,
and staff who reach it need a way to their salon's sign-in.

## Decision

- `/signin` on the platform's own address shows one box: "Your salon's address", with the rest of the address
  (`.bookleo.co.uk`) beside it. The platform home links to it ("Sign in to your salon").
- What was typed comes down to the salon name (`TenantSlugRules.FromTypedAddress`), so the name alone, the whole
  address or a pasted link all work.
- A well-formed name of an open salon is redirected to that salon's own `/admin`, which asks for the sign-in there.
  The address is built by `IPublicUrlBuilder` from configuration, never from what was typed.
- An unknown, closed or malformed name gets one plain message on the same page and no redirect.
- On a salon's own address, `/signin` simply goes to `/admin`.
- It is a GET form (nothing changes), so there is no anti-forgery token. The lookup shares the sign-in rate limit per
  address.

## Why

- Sign-in stays on the salon's own address, where its cookie belongs (ADR 0009). A password typed on the platform
  address would need a cookie for every salon, or a hand-off between hosts. This page avoids both: it only finds
  the salon.
- **No look-up by email.** "Type your email and we'll find your salon" would tell a stranger which salon a person
  works at. The salon's address is public anyway, because its booking pages carry it, so saying a name is unknown
  gives nothing away.

## Consequences

- Each salon still needs its address added on the host (one alias per salon on MonsterASP until a wildcard binding
  exists; see the domain notes). A salon that exists in the app but has no alias yet is redirected to an address that
  does not answer.
- If staff ever work at several salons, this page still asks for one address at a time. That is fine for now.
