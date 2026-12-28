# 0160. The desk books at short notice

Status: Decided — owner's request (2026-12-28), Tier 1
Date: 2026-12-28
Changes ADR 0012, which kept the desk to the salon's notice as well.

A salon asks clients for notice (an hour by default) so that nobody books online a visit the team has not seen. The same
rule stopped reception from booking somebody standing in front of them.

## Decision

- `BookingSettings.MinNoticeMinutes` applies to what clients do online: booking, changing a visit, waitlist offers.
- The desk and the diary may book or move a visit to any free start that has not begun yet. Working hours, other visits,
  the start times on the clock and how far ahead the diary is open stay as they were.
- Who is asking is already said on every call (`GapAudience`, ADR 0135), so there is no new setting.

## Rollback

Revert the merge. Nothing is stored.
