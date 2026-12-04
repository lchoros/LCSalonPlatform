# 0101. One level of subcategories

Status: Decided — owner may veto
Date: 2026-11-28
Issue: the owner — service categories need subcategories, e.g. Hair → Kids / Men / Women. The demo price list
already says so in its names ("HAIR KIDS 21", "HAIR MEN 17", "HAIR WOMEN 01"), and 45 of its 66 services sit under
one "Hair" heading.

## Context

ADR 0013 gave a salon one flat list of categories, and ADR 0032 turned them into tiles on `/book` and the admin list.
A salon with one big category (Hair) has no way to split it for its clients except by renaming services.

## Decision

- **Two levels, never more.** `ServiceCategory.ParentId` (nullable) points at the top-level category a subcategory
  sits under. Only a category without a parent can hold subcategories (`CategoryTree.CanHoldSubcategories`); the
  validator refuses anything else, read through the tenant filter. The "add a subcategory" route answers 404 for a
  parent that is a subcategory, another salon's category or unknown; a crafted `ParentId` on the top-level form gets
  the validation message. A service is filed under either level.
- **Names are unique among siblings only**: "Colour" may sit under "Hair" and under "Men", and a subcategory may be
  called like a top-level category. Top-level categories stay unique as before. The unique index moves from
  `(tenant_id, name)` to `(tenant_id, parent_id, name)` with nulls not distinct, so top-level names still collide.
- **The rules live in one pure place, `Salon.Core.Catalog`**: `CategoryTree` (order, parent, "shown", picker labels),
  `CategoryFilter` (what a list offers and what an address chooses) and `CategoryPath` ("Hair > Women" in a file).
  Order is each top-level category by sort order then name, followed by its own subcategories by theirs. Data that
  breaks the rule anyway (a parent that is gone, a third level) stands at the top rather than vanish.
- **Switching off**: a subcategory has its own on/off. A parent switched off hides its subcategories from the
  pickers and from `/book` too, but their own flags stay as they were, so restoring the parent brings them back.
- **Admin categories page**: subcategories indented under their parent with the same rename and off/on forms; each
  top-level row has an "add a subcategory" form; a new one goes last among its siblings.
- **Service forms**: one picker, each top-level category followed by its subcategories labelled "Hair › Women". A
  service in a hidden category keeps it on its own form.
- **Admin service list**: one tile per top-level category, as before; choosing it lists all of it. Inside the
  category's group a subcategory gets a smaller heading before its first service (with a badge when off).
- **`/book`**: the first row stays the top-level categories in use. Choosing one with subcategories that are shown
  and hold an active service adds a second, smaller row of pills: "All Hair", then each subcategory. The address
  carries one id (`?category=`); a subcategory id marks its parent in the first row and itself in the second. Search,
  pages and "add another service" (ADR 0095) keep it. An id the row does not offer chooses its parent or nothing;
  no address is an error. A subcategory's cards wear its parent's accent colour. The second row is the shared
  `_FilterTiles` partial with `IsSecondRow` (ADR 0032), not a new component.
- **Price list file** (ADR 0066, 0073): a subcategory is written and read as `Hair > Women`. Import adds what is
  missing, parent first; a plain heading is a top-level category as before. An existing top-level category whose own
  name contains ">" is still matched whole first.
- **Demo salon**: Hair gets Kids, Men and Women, and its services are filed under the one their name says.

## Consequences

- Additive migration `ServiceSubcategories`: `service_categories.parent_id` (nullable, FK to itself, restrict on
  delete), a check that a category is not its own parent, an index on `parent_id`, and the unique index replaced as
  above. The replacement is looser than the old one, so existing data always fits. Rollback: the `Down` drops the
  column and restores `(tenant_id, name)`; it fails if two categories now share a name under different parents, which
  must be renamed first.
- No delete for categories exists yet; when one comes, restrict means a parent with subcategories cannot be removed
  until they are moved or deleted.
- The two-level rule is in the code, not the database: a check cannot see other rows. `CategoryTree` copes with a
  third level should one appear.
- New strings in en-GB and pl-PL (`Catalog.Categories.*Subcategor*`, `Booking.Public.AllInCategory`,
  `Booking.Public.Subcategories`).
- Not built: reordering (still a later slice, as for categories), moving a category between parents, a second row on
  the admin list, and subcategories in the mobile booking API.

## Alternatives considered

- **Tags instead of a tree**: a service could sit in many; the booking page would need a different filter and the
  price list file a different column. More than the owner asked for.
- **Any depth**: no salon asked for it, and every list, picker and file would need a recursive form.
- **Subcategories as tiles in the first row**: Hair, Hair › Women, Hair › Men... crowds a phone screen and loses the
  sense that Women is part of Hair.
- **A separate `service_subcategories` table**: two kinds of heading for a service to point at; one table with a
  parent keeps `Service.CategoryId` as it was.
