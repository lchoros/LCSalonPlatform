# 0164 — The visitor's address behind Cloudflare

- **Status:** Proposed — Tier 2 (sign-in limits), the owner merges
- **Date:** 2026-12-28

## Context

The host has bound `*.bookleo.co.uk` to the app, so a new salon needs no work at the host. The wildcard's HTTPS goes through
Cloudflare's proxy: browsers see Cloudflare's certificate, and Cloudflare talks to us with its Origin certificate. Every
connection then comes from Cloudflare. The limits per network address (sign-in, booking, codes) would count all visitors
behind one Cloudflare address as one person, and a busy hour would lock clients out.

## Decision

- **The address comes from `CF-Connecting-IP`, only when the connection comes from one of Cloudflare's published ranges.**
  Anybody else who sends the header is ignored, so nobody escapes a limit by naming another address.
- **Not `X-Forwarded-For`:** Cloudflare adds to what the visitor sent there.
- **The ranges are in the code**, with the date they were read. No download at start: a site that cannot fetch a list must
  still start. They change rarely. A new range that is missing here means a shared limit for its visitors, not a hole.
- The framework's own forwarded-headers middleware does the work. No package, no setting. Without Cloudflare nothing changes.

## Limits

- Somebody can reach us through Cloudflare from an account of their own. Cloudflare still writes the header, so they can
  hide behind Cloudflare's services at most, as behind any other proxy.
- The server also answers directly, without Cloudflare. Those visitors are counted by their own address, as today.

## Rollback

Take the line out of `Program.cs`, and set the wildcard record in Cloudflare to "DNS only".
