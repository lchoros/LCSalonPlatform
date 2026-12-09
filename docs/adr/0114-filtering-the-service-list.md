# 0114. Filtering the service list

Status: Decided — owner may veto
Date: 2026-12-09
Issue: the owner (2026-12-08) — "some modern filtering" on the public service list, pointing at Versum-style pages (a
search at the top, services grouped under headings). The scope below was set by the orchestrator.

## Context

Step 1 of the booking (`/book`, `Features/Booking/ChooseService`) already has a search with a button, a first row of
category tiles with "Popular", a second row of subcategory pills (ADR 0101), pages of twelve, "Book with Anna" (ADR
0109), and swaps only the part of `<main>` that changed (ADR 0103). What it lacks against a modern page: the list does
not follow the search until Enter, a tile does not say what it holds, a category with subcategories is one long run
split over pages, and an empty search only offers "Show all services".

## Decision

- **Search as you type, opt-in.** `SearchBoxModel.Live` (shared `_SearchBox`, ADR 0032) marks the form with the class
  `is-live`; only `/book` switches it on. A class, not a data attribute, because Razor writes a `data-` attribute even
  when its value is null, so every other list would have carried it. `swap-part.js` (ADR 0103) listens for typing in a
  live form and asks for the list 300 ms after the last key, with the form's fields minus empty ones (no bare `q=`).
  - The address follows with `replaceState`: back leaves the search, not every pause. A tap, a page or Enter is still
    a step in the history.
  - **The field is never replaced by what comes back** (`keep` in `swap`): ADR 0103's rule replaces an element whose
    attributes differ, and the answer's `value` differs from what is being typed. Kept, the field keeps the focus, the
    caret and anything typed while the answer was on its way; the next pause asks again.
  - **A newer question always wins**: each request aborts the one before, and an answer that is not the latest
    request's is dropped (as before). The same question as the one shown is not asked again unless an older one is
    still in flight. A tile, a page or Enter cancels a pause still counting.
  - **"Clear"** in a live form empties the field at once, leaves the focus in it and swaps the list (a history step,
    as a tap). Enter still submits and, as before, closes a phone's keyboard.
  - The page does not scroll under the field while the client types.
  - Without script it is the same GET form as before.
- **Counts on every tile.** "All", "Popular", each category, "All {category}" and each subcategory say how many
  entries they hold under the current search and the current person, whichever tile is chosen, so a client sees where
  the search matched. An entry is a row of the list (options of one service are one row), the same unit as the pager's
  "1 to 12 of 14". Pure rule `CatalogueCounts` (Core) counts once over the entries already built from the services
  already read: no query per tile, and nothing is priced for a count, so ADR 0103's fix (only the shown entries are
  priced) stands.
  - Shown as a small grey badge beside the label, drawn by CSS from `data-count` on an empty `aria-hidden` span, so the
    tile's text stays its label. Its accessible name says it in words: `aria-label` "Hair, 12 services" (`Booking.Public
    .TileCount.One/.Many`; Polish "Włosy, usługi: 12"). `FilterTile.Count`/`CountLabel` are null on every other list,
    which renders exactly as before; the `aria-label` is written first in the tag so the rest of the tile's markup is
    unchanged.
  - **A tile that holds nothing stays**, pale (grey text, grey border, no glow, still AA contrast), and is still a
    link that leads to the empty result below. Removing it would make the row jump while the client types.
- **A chosen category shows its services under subcategory headings.** One rule for headings, in pure
  `CatalogueSections`: the whole list, a chosen subcategory and "Popular" stay one run without headings (the owner,
  2026-11-25: the tiles name the categories, `BookableEntry.CategoryName` is not shown). A chosen top-level category
  that has subcategories to offer, with none of them chosen, lists the services filed directly under it first,
  without a heading, then each subcategory's under an `h2` (`subgroup-heading`, the admin list's own class); a
  subcategory with nothing found has no heading. It fits one page while it holds at most
  `ServiceChoice.WholeCategoryLimit` (40) entries; above that it pages in twelves as before, each page with the
  headings of what it shows. The subcategory pills still narrow to one subcategory, paged as before.
- **An empty search says what was searched**: "No services match." then "You searched for “cut” in Brows." (or
  without "in …" when no tile narrows it), with "Clear search" (the tile and the person kept) and, when a category,
  subcategory or "Popular" is chosen, "Search all services" (the search kept, the tile dropped). Both swap in place.
  Without a search the old "Show all services" stays.
- **Screen readers**: the polite status line of ADR 0103 reads the pager's summary, and now, on a list without a pager,
  an `sr-only` line marked `data-swap-summary` ("14 services"), or the empty result's first line. The headings are real
  headings.

## Consequences

- No migration, no new dependency, no change to the booking API or the mobile app. New strings in en-GB and pl-PL.
- Two existing integration tests now expect the empty search's "Clear search" button (`no-match-clear`) where they
  expected `show-all`: the same address and class, a new label. One regex that read tile links from `<a href=` now
  allows the leading `aria-label`.
- A pale tile is still tappable; the owner may prefer it inert.
- The count badge is drawn by the stylesheet: an unstyled page (CI) shows the label only, the name still carries the
  count.

## Alternatives considered

- **Hiding tiles with no match**: a calmer row in a narrow search, but the row reflows on every pause and a client
  loses the place they meant to tap.
- **Counting services instead of rows**: "Keratin" with three lengths would count three while the list shows one row.
- **Headings on the whole list** (one per category): what the owner removed on 2026-11-25; the tiles name them.
- **A separate live-search script**: it would need its own fetch and patch; the swap module already has both and the
  in-flight rules.
- **Searching on the client** over the rows already in the page: the list is paged, so the page does not hold every
  service, and the address would not stay honest.

## Rollback

Set `Live` back to false in `ChooseServiceController.Search` to return to Enter-only search; drop the `Counted` calls
for plain tiles; set `bySubcategory` false in the handler for one run. Each part stands alone and none touches data.
