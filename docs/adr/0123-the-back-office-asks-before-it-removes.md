# 0123. The back office asks before it removes

Status: Decided — owner may veto
Date: 2026-12-09
Issue: audit of the back office on main, 2026-12-09: several buttons removed something for good on the first tap.

## Context

The back office already has one way to ask first, without script (ADR 0092): the button is the `<summary>` of a
`<details class="confirm">`; it opens a short question with the red button that really does it, and a second press on
the same button closes it again. Cancelling a visit (on the card and the day list) and putting back the standard text
of a message template use it. Other buttons that remove something that cannot be put back with one tap still acted at
once.

## Decision

**The rule: a button asks first when what it removes cannot be put back with one tap.** It uses the same
`<details class="confirm">` markup and styles, with one wording family in both languages:

- the button keeps its words ("Remove photo") and opens the question; pressed again, it closes it (the way out);
- the question says what is lost, in a sentence that ends with a question mark and its consequence
  ("Remove this photo? Clients see the first letter of the name until you upload another.");
- the red button inside says "Yes, …" ("Yes, remove the photo") and is the only form that posts.

The server actions do not change: same routes, permissions and anti-forgery. Without script the first press only
opens the question. A page whose part is swapped by `swap-part.js` (ADR 0103) gets fresh, closed questions from the
server, so they keep working after a swap. No new script, no shared partial: each place is six lines of markup, and the
existing three (cancel on the card and the day list, reset a message) differ in their test ids and fields enough that
a partial would not be smaller.

Now asking first:

| Place | Question (en-GB) |
|---|---|
| Undo a diary import (`Appointments/UndoImport`) | "Take this file out of the diary? 2 visits are removed. Reading the same file in again brings them back." (counts the visits that go) |
| Remove a staff photo (`Components/StaffPhotoForm`) | "Remove this photo? Clients see the first letter of the name until you upload another." |
| Remove a service picture (`Components/ServicePhotoForm`) | "Remove this picture? Clients see the first letter of the name until you upload another." |
| Switch a calendar feed off (`Staff/ManageCalendarFeed`) | "Switch the address off? It stops working for good, and calendars that read it go empty. Switching on again makes a new address to pass on." |
| Make a new calendar feed address (same page, found in the sweep) | "Make a new address? The old one stops working at once, and the new one has to be passed on to this person." |
| Delete time off (`Staff/TimeOff`) | "Delete the time off for 14/12/2026? Those times can be booked again." |
| Take a client off the waitlist (`Appointments/Waitlist`) | "Take Olivia Brown off the waitlist? Their place in line is lost: put back on, they start at the end." |
| Let a kept time go (`Appointments/Waitlist` and `Appointments/DayList`) | "Let this time go? It is no longer kept for Noah Adams: anybody can book it, here or online." |

Stays one tap, and why:

- **Removing a product from a bill at the till** (`Payments/Checkout`): put back with one tap, and the desk does it
  with a client waiting.
- **Switching a calendar feed on**: nothing is lost.
- **Hiding a category or subcategory** (`Catalog/ManageCategories`) and **retiring a payment method**
  (`Settings/PaymentMethods`): each has a "Restore" button beside it in the same list.
- **Visit steps** (confirm, arrived, complete, no-show, on the card, the day list and "Visits without an outcome"):
  kept one tap by the owner's decision in ADR 0092.
- **Steps that are already a deliberate form or page**: a product return and a voucher refund (already behind a
  disclosure), a stock write-off (quantity), waiving a fee (a reason is required), closing the till, the erase and
  merge pages, and the import previews (each is its own confirm page).
- **Returning a deposit** (`Payments/VisitDeposit`): a form with the method chosen and the amount on the button. It
  could ask first too, but payments are Tier 2, so it is left for the owner to decide.
- **The salon's photos on About us** (`Components/SalonPhotosForm`): being reworked in another lane at the same time;
  the same rule should be applied there.

## Consequences

- Each of these is two presses instead of one. The question appears under its button inside the same card, so on a
  390 px phone nothing moves sideways and the next control is pushed down, not covered.
- A screen reader hears the summary's words (with the client or the dates where the old button said them) and the
  question as ordinary text; the keyboard opens and closes it with Enter or Space.
- Tests: integration tests read each question (summary, question, red button, the only form that posts) and post the
  answer; browser walks open, keep and answer the undo import, time off and waitlist questions with axe passing.
