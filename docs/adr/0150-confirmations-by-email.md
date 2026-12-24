# 0150. A booking confirmation goes by email, not also by text

Status: Decided — owner's request (2026-12-24)
Date: 2026-12-24
Changes ADR 0025 for one message: the confirmation went by text and by email.

## Decision

- A client who has an email address gets the confirmation by email only. The email already holds the visit, the link to
  change or cancel it and, where clients have accounts (`Features:ClientPortal`), the link to all their bookings.
- A client who cannot be emailed (no address on the card, or the salon has emails off) is still texted.
- `NotificationSettings.TextConfirmations`, off by default, brings the text back for one salon: "Also text the
  confirmation" on the Reminders page.
- Reminders and messages about a cancelled or moved visit are unchanged: by text and by email.

## Consequences

- One text fewer for every booking by a client with an address.
- A client who mistyped the address gets no confirmation message. They have seen the confirmation page, and the reminder
  still comes by text. With the emailed booking code (ADR 0149) the address is proven before the visit is booked.
- It applies to salons already on the platform, because it is the default. A salon that wants the text ticks the box.

## Rollback

Tick the box for the salon, or change the default back to on. There is no migration.
