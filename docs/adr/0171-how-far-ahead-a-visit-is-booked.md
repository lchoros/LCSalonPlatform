# 0171. How far ahead a visit is booked

Status: Decided — owner may veto
Tier: 1
Date: 2026-12-28
Changes ADR 0012 (the salon's days ahead held the desk as well), ADR 0111 (the "Start times" page had one field) and
ADR 0125 ("My day" went 60 days ahead).

`BookingSettings.MaxAdvanceDays` (60) stopped reception as well as clients, and no page let a salon change it. A regular
could not be given a visit ten weeks ahead, although the checkout offers up to 52.

## Decision

- **The desk books and moves up to a year ahead** (`BookingSettings.DeskAdvanceDays`, 365). A constant, not a setting:
  it covers the regulars who book their whole year and still stops a mistyped year.
- A day past it is refused in its own words, with the last day, on the booking form, the visit's card and a drop on the
  diary (`TooFarAheadException`). The date fields carry the same last day.
- **Clients online keep the salon's own number**: booking, changing a visit, the waitlist's texts and the app. The owner
  sets it on "Start times", 1 to 365 days, 60 to begin with. Clients never reach further than the desk.
- A stored number outside 1 to 365 counts as the nearest of the two (`OnlineAdvanceDays()`), so no page breaks on it.
- "My day" and the calendar address reach the desk's last day, so nobody has a visit they cannot see.
- A visit booked past the online days is still its client's to see and cancel. Its change page opens on the last days the
  salon takes online, the nearest to the visit; another time on the far day itself is for the desk.

## Rollback

Revert the merge. Visits already booked further ahead stay, and every page still shows them. No migration.
