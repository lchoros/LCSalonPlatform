# 0103. Swapping the part that changed

Status: Decided — owner may veto
Date: 2026-12-01
Issue: the owner on the pilot host — "changing service category you can see a lag when page is reloaded; I know it is
a test server but I am sure it could be handled differently; please identify others in the system."
Audit: `docs/audits/2026-12-01-full-page-reloads.md`

## Context

ADR 0032 made every list a set of addresses: a category tile, a search and a page are plain links and GET forms, so
they can be shared, the back button works and the page works without script. The cost is that each tap loads the
whole document again. On the pilot host a load takes long enough to see: the page goes blank, repaints from the
top, and on a phone it jumps. The booking's time page already escaped this (ADR 0094, stage 6) with a script of its
own; every other list and day arrow still reloads.

CLAUDE.md names htmx, but the repository does not ship it: there is no htmx file under `wwwroot`, and adding one is a
new runtime dependency (Tier 2). The time page's script shows the shape that works without it.

## Decision

- **One small module, `wwwroot/js/swap-part.js`, loaded once from the layout's head.** It does nothing on a page that
  does not ask for it.
- **A control opts in with `data-swap`**: a link inside an element marked `data-swap`, or a GET form marked with it,
  whose address is the same page (same path, another query). The three shared list partials carry it (`_FilterTiles`,
  `_SearchBox`, `_Pager`), so the booking page and every admin list that uses them take part at once; a few pages add
  it to their own controls (the day list's arrows, the cash-up day, report periods, the client search, the desk's
  booking form, the public change-a-booking day and person).
- **The same address, the whole page, only the changed parts swapped.** The script fetches the address the link
  points to, as a page load would, and walks `<main>` beside what came back: a node equal to its counterpart is left
  alone, an element with the same attributes keeps itself and has its children compared, anything else is replaced.
  So the heading, the tabs and the tiles that did not change stay the very same elements and cannot blink. The server
  does not know or care that a script asked: there is no second rendering path to keep in step.
- **The address and the history behave as before**: each new view is a step in the history (`pushState`), back and
  forward swap again, a reload or a shared address renders the same view on the server. `document.title` follows.
- **While waiting** the control that was tapped goes pale and the pointer says "busy"; nothing else changes, so there
  is never a blank area. **On arrival** only what was replaced comes up from pale, with the booking's own keyframes
  (ADR 0094), and only for people who have not asked for less motion.
- **Focus and scroll**: where the focused element was replaced, its counterpart (same id, or same test id and key) takes
  the focus without scrolling; a text field is not refocused, so a phone's keyboard closes as after a page load. When
  the first changed part is above the screen (a page link at the foot of a long list) it is brought into sight.
- **Screen readers**: one polite status line, kept in the page, says "Updated." and the list's "1 to 12 of 14" where
  it has one. The words come from the resource files (`Common.Swap.Updated`, en-GB and pl-PL) through an attribute on
  the script element, so the script holds no text.
- **Anything unexpected falls back to the browser**: a failed fetch, a redirect, an answer that is not a page with a
  `<main>` — the link is followed. Without script nothing changes at all.
- **One cheap server fix found on the way**: the booking list priced (read staff prices for) every active service on
  every tap; it now prices only the twelve entries of the page shown.

## Consequences

- A category, search or page change on `/book` costs one request and a repaint of the list only; no blank page, no
  jump to the top, the back button as before.
- Every page now loads one more small module (cached). A page whose own script binds to elements inside `<main>` must
  not opt in until that script listens on the document instead: the calendar (drag and drop) and the calendar card
  (auto-submit) are left out for that reason and are listed in the audit as later work.
- The swapped region is `<main>`. A change that shows outside it (the admin side menu, the language) cannot come from
  a same-path control today; if one ever does, the control must not carry `data-swap`.
- The E2E helper `ReachAsync` also waits while `main` is busy, so a walk never reads a list between the new address
  and the new content.

## Alternatives considered

- **Vendoring htmx** (`hx-get`, `hx-select`, `hx-push-url`): the same effect, but a new runtime dependency (Tier 2),
  and its plain swap replaces the whole target, which blinks the tiles the finger is on, unless a second package
  (a morphing extension) comes with it.
- **Client-side show and hide of categories on `/book`**: the list is paged (twelve entries a page), so not every
  category's services are in the page; the address would need script to stay honest anyway.
- **A partial-only response for script requests**: smaller answers, but a second way to render each page that tests
  would have to keep equal to the first; the lists are small and the whole page compresses well.
- **Extending `booking-slots.js`**: it is the time page's own, with rules about which part of that page changes; the
  shared lists need a general rule.

## Rollback

Remove the script line from `_Layout.cshtml`: every control is a plain link or form again and works as before. The
`data-swap` attributes are inert without the script. The handler change in `ChooseServiceHandler` stands alone.
