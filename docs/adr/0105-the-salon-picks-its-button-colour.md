# 0105. The salon picks its button colour

Status: Decided — owner may veto
Date: 2026-12-05
Issue: the owner — "add couple of more themes, so basically user can pick, that purple is too strong I think, some
more calmer green, something dark"; then "leave a theme for now, just different buttons like green calm, calmer
purple, calm blue etc"; "admin set his own buttons, not user".

## Context

ADR 0080 put every colour of a control behind eight `--color-brand-*` names in one `@theme` block of `Styles/app.css`,
so a re-skin changes that block and nothing else. The purple it settled on (`#5b3fe0`) reads as strong to the owner,
and a salon's own logo and photos may not sit well beside it. He does not want a theme system or a client choice now:
the salon's owner picks the colour of the buttons, and clients see the salon as the salon chose it.

## Decision

- **A typed setting, `LookSettings.ButtonColour`** (via `ISettingService`, per salon), with the colours on offer in
  `ButtonColours.All`: `purple` (today's, the default), `lavender` (calm purple), `sage` (calm green), `blue` (calm
  blue), `rose` (dusty rose) and `charcoal`. A saved value that is no longer offered shows as the purple.
- **`/admin/settings/look`, "Button colour"**, in the settings menu after "Salon details", behind `Settings.Manage`
  (owner only). Each colour is a radio with its name and a sample button in its own shades.
- **The layout puts the salon's colour on `<html data-accent="…">`** on every page of the salon: its booking pages and
  its back office alike. Pages with no salon carry `purple`. Settings are cached per tenant, so this costs nothing.
  The attribute is always written, `purple` included, because Razor writes a `data-*` attribute even when its value is
  null.
- **`[data-accent="x"]` blocks in `@layer base` swap the brand shades**, so every component that already speaks
  `--color-brand-*` follows without a change. A ninth shade, `--color-brand-pale`, replaces the one hard-coded purple
  (the pale "add another service" link). The purple block repeats the theme itself, so a sample button can wear the
  purple on a page that wears another colour.
- **Only buttons and chosen states follow the colour.** The category tiles' gradient borders, the hairline at the top
  and the rainbow under page titles keep their own colours: they are decoration, not the salon's colour.
- **Each set keeps the contrast the purple keeps** (WCAG AA): white on the button and on its pressed shade, the colour
  on its soft and misty washes, deep text on the soft wash, and the pale text on the page, each at 4.5 to 1 or more.
  The calm green was darkened from `#467560` to `#406d59` to pass on its soft wash. An architecture test
  (`ButtonColourStylesheetTests`) fails when a colour on offer lacks a shade or a check, and pins the purple set to the
  theme.

## Consequences

- A salon that never opens the page looks exactly as before.
- Adding a colour is three edits: `ButtonColours.All`, a `[data-accent]` block, and its name in both languages; the
  architecture test checks the first two agree.
- **Not done here, on purpose:** a full theme or a dark page for clients, and a colour per staff member. The owner
  asked next for **dark mode that each signed-in person (owner or staff) turns on for themselves** in the back office;
  that is its own PR and ADR, and it will layer on these names (a dark page swaps the stone greys; the salon's colour
  stays).

## Rollback

Revert the PR. The `Setting` rows named `LookSettings.ButtonColour` are then never read; they can stay or be deleted.
No migration.