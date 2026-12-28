# 0167. Changing a visit further ahead, and after its service or person is switched off

Status: Decided — owner may veto
Tier: 1
Date: 2026-12-28
Changes ADR 0021 (the change page showed two weeks) and ADR 0016 (the card had no times for a retired service).

## Decision

**The client's change page** has the days of the booking's time page: the same row, arrows and month, up to the salon's
own "how far ahead". Both pages ask `DayWindow` for their days and draw them with `_DayArrows` and `_DayRow`.

- It opens on the two weeks that hold the visit, not on today, so a visit six weeks away can be moved by a day without
  paging. The arrows go back to today.
- When the tapped time has just been taken, the same day is shown again.
- Notice, free-change hours, gaps and who offers the service stay as they were. The server's check did not change.

**The desk** can move a visit of a service that was retired later, by drag and by the card.

- What has to fit is the visit's own length and gap, for whoever takes it. The retired service's length is only what was
  sold once, and a person's own length for it no longer matters.
- Only for the desk and only for that visit (`GetSlotsAsync` with the visit and `GapAudience.Desk`). Online, and for
  anything new, a retired service is refused as before.
- A person marked as not offering the service still cannot be given the visit.

**A person who takes no more bookings** is not named in the card's move form, which starts on the first person who does.
A drop on their column is refused, also when the visit is theirs already: it can only go to somebody else.

## Rollback

Revert the merge. Nothing is stored and no address stops working.
