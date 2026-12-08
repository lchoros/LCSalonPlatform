# 0104. Who with is a step of its own

Status: Decided — owner may veto
Date: 2026-12-04
Issue: the owner — "after service one more step needed to choose staff as this is most important for clients after
staff" (after the service, the person matters most to a client)

## Context

Since ADR 0094 (stage 6) the client went from the service straight to the time page. Who with was a card on that page
with a **Choose** button that opened a sheet; until it was answered Continue stayed grey and pointed at it (ADR 0096).
The question was asked, but late, after the client had already looked at days and times that might not be the chosen
person's.

## Decision

- **The booking is four steps: Service → Staff → Time → Your details.** A tap on a service (a variant, the "Book"
  button in its description sheet, a service added to a visit) leads to `/book/{service}/staff`, a page of its own
  that asks "Who would you like?".
- **The page**: the service in a grey card (name, price, length; "from" where people charge differently), then rows
  like the price list's: "Anyone available — the first free person" first, then each person who offers the service
  with their face (ADR 0088). Where people charge differently (ADR 0018) each row says that person's own price and
  length. A tap anywhere on a row answers; every answer goes on to the time page with it. The way out asks first
  (ADR 0094), the way back is to the list the service was picked from. No footer, like the time page.
- **Nothing to ask, no step.** Where one person (or nobody) offers the service, or the address already carries the
  answer, the step sends the client straight on to the time page (302). A salon of one never sees it.
- **One service at a time.** The step asks about the first service of the visit whose answer is owed, or the one
  `line=` names. An added service (ADR 0095) gets its own staff step, which says "Who would you like for …?"; its
  answers go into `with=` as before (ADR 0096). Back from it is to the list that adds, without it.
- **The time page is unchanged**: its staff card still says who, and **Change** still opens the sheet, which with a
  time tapped offers only the people free then. Reached without an answer (a waiting-list message's link, an address
  from before this step), it still asks as it did: "Not chosen yet · Required", Continue grey.
- **Steps**: on a desk four bars (Service, Staff, Time, Your details), "Step n of 4". On a phone the small words count
  from the staff step, as they counted from the time page before (the owner, 2026-11-26): staff "Step 1 of 3", time
  "Step 2 of 3", details "Step 3 of 3". The count is the same whether the staff step was shown or skipped.
- **One reading of who does what.** The time page's handler and the staff step both read the visit's lines through
  `IVisitLineReader` (moved out of `ChooseSlotHandler`, no change in behaviour), which now also carries each
  person's own price and length per service (`VisitLine.Offers`).

## Consequences

- One more page for a client who has a choice of people, and one tap fewer on the way: "Anyone available" is one tap
  here, where the card's Choose and then the sheet's answer were two. Clients who book a particular person — most returning clients — choose
  them before seeing times, and the days and times they see are that person's.
- A salon of one person pays one redirect per booking (no extra tap).
- No migration, no new setting, no new script. The page is plain links and works without JavaScript.
- E2E: the walks pass the staff step; the time page's own sheet and its "answer still owed" behaviour are checked by
  opening the time page's address without the answer, which is how a message's link reaches it.

## Not done

- The wide-screen "Your booking" card beside the staff step (the details and code pages do not have it yet either).
- Showing each person's first free time on their row: one availability search per person on every visit to the step.
  Worth it if the owner wants it.
- A salon setting to go back to "time first, who with in the sheet": one line in `ChooseServiceViewModel.ServicePath`
  if the owner wants it.

## Amended 2026-12-08: faces, and no prices

The owner, on seeing the step live: "can we change this so it will look as before, no need for prices here ...
previously you had nice circles, you just picked staff".

- **The people are faces side by side**, the same circles as the time page's own sheet (ADR 0096): "Anyone available"
  first, then each person who offers the service with their photograph or their initial, the name underneath. A tap on
  a face answers. The rows like the price list's, with a "Choose" word at the right, are gone.
- **The step names no price and no length.** The service is said by its name alone (and "Who would you like for …?"
  for an added service). A person's own price and length, where people charge differently (ADR 0018), are said where
  they were before this step existed: on the time page, once that person is chosen, and in the total.
- Everything else of this ADR stands: the order of the steps, when the step is skipped, where each answer leads.
