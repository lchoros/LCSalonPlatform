# 0110. Filing services under subcategories in one go

Status: Decided — owner may veto
Date: 2026-12-08
Issue: the owner — "can we get subcategories in as well?". Subcategories exist (ADR 0101), but a salon that came over
with a flat list has everything in one big category: the pilot salon has 26 services directly under "Hair", named like
"HAIR KIDS 21: Boy's Haircut", "HAIR MEN 17: Haircut Scissors", "HAIR WOMEN 01: Full Colour". Filing them under Hair →
Kids / Men / Women meant saving each service's form, 26 times.

## Decision

- **One page per top-level category**: `Catalog/FileServices` at `admin/services/categories/{id}/file`, with the
  categories page's permission (`Catalog.Manage`, owner and manager). The categories page links to it ("File services
  under subcategories") under each top-level category that has at least one subcategory. Any other id (a
  subcategory, a category without subcategories, another salon's or an unknown one) is a 404 on both verbs.
- **The whole family, one picker each**: every service of the category and of its subcategories, in use or not, in the
  admin list's order (`ServiceGrouping`). Each row has the service's name as the label of a `<select>`: the category
  itself, then its subcategories in their order; a subcategory that is switched off is still offered, marked
  "(inactive)". A service out of use carries a "Not in use" badge. One Save for the page; no script.
- **Suggestions from the name** (`ServiceFiling` in `Salon.Core.Catalog`, pure and unit-tested): a service filed
  directly under the top-level category gets its picker pre-set to a subcategory when its name holds that
  subcategory's name as a whole word, in any case (letters and digits either side end the match, so "Men" is not
  found in "Women", "Menswear" or "Men1"). Only switched-on subcategories are suggested. Two different subcategories
  named ("Men and women consultation") suggest nothing. A service already in a subcategory is never suggested
  elsewhere. A suggested row carries a "Suggested" badge; nothing moves until the owner saves.
- **Save** sends every row's service id and place. The validator, through the tenant filter only, refuses the whole
  save when a place is outside the family or a service is not of the family (another category, another salon, an
  unknown id, or the same service twice), with a message and the page as the database has it; nothing half-applies.
  The handler changes only the category of the services whose answer differs from where they sit, publishes
  `ServiceUpdated` for each (as an edit of a service does) and the page returns to the categories page with
  "N services filed." or "Nothing changed.". Anti-forgery on the POST.
- Nothing else changes: no migration, no setting, no change to the public pages, the service forms or the price list
  file, which still never moves a service between categories (ADR 0066).

## Consequences

- New strings in en-GB and pl-PL (`Catalog.Categories.FileServices`, `Catalog.FileServices.*`); the owner's guide
  step on categories mentions the page.
- A `.badge` / `.badge-suggested` pair and `.filing-row` in `Styles/app.css`.
- Rollback: revert the commit; no data shape changed, and services already filed simply stay where they were put.
- Not built: filing across top-level categories (moving Nails services into Hair), suggestions from anything but the
  name, and a suggestion for an uncategorised service. Each can come later on the same page if a salon asks.

## Alternatives considered

- **Moving through the price list file**: the file already names `Hair > Women`, but ADR 0066 deliberately keeps a
  re-import from moving a service, so a spreadsheet slip cannot silently reshuffle a live list. Changing that rule for
  this case would weaken it for every import.
- **Per-service forms only**: what exists today; 26 saves for the pilot salon, and no overview of what sits where.
- **Automatic filing without a preview** (file by name the moment a subcategory is added): fast, but a name such as
  "HAIR MEN 30" under Women would move without anyone seeing it, and an owner who named services loosely could not
  say no. The page shows the suggestion and the owner decides.
