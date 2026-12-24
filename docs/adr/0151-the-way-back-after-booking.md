# 0151. Going back after booking leads to the confirmation

Status: Decided — owner's request (2026-12-24)
Date: 2026-12-24

After booking, a client could press Back to the details, send them again and get a second code (or, signed in, be told
the time was refused). The visit was never booked twice, but the refusal came only after the code was typed, and read as
if something had gone wrong.

## Decision

- The browser that books a visit keeps a cookie, `salon.booked`: the salon and the visit's id, protected, for one day,
  on `/book` only. Nothing about the client is in it.
- The details page, its form and the signed-in button first look whether that visit is the one asked for: the same
  service at the same time, with the same person where one was chosen, and still standing. If so they lead to its
  confirmation. Nothing is sent and nothing is booked.
- The visit itself is read each time. One that was cancelled or moved no longer matches, so the time can be booked again.
- The details and the code page are `no-store`, so Back asks the salon instead of showing the page as it was.
- The service, staff and time pages stay open: the client may want a second visit.

## Not done, on purpose

The page never says "you already have a booking" because of a typed number or address. That would tell a stranger whether
somebody has a visit. Only the browser that made the booking is recognised.

## Consequences

- Two people booking on one phone, the same service at the same minute, both with "anyone available": the second is shown
  the first one's confirmation. Choosing a person for the second, or "Not you?" on the form of another time, gets them the
  form.
- Only the last visit is remembered. Going further back, to an older one, behaves as before: the diary refuses it.

## Rollback

Revert the change. There is no migration; the cookie runs out by itself.
