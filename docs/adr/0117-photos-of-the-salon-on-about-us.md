# 0117. Photos of the salon on About us

Status: Decided — owner may veto
Date: 2026-12-09
Issue: the owner, 2026-12-08 — "staff page and about us similar to what versum do"; ADR 0108 left "photos of the
salon" not built

## Context

A Versum salon page opens with photos of the room. Our "About us" page (ADR 0108) says who the salon is in words only.
Staff faces (ADR 0088) and service pictures (ADR 0100) already answered how an uploaded picture is judged, stored,
served and cached on a host whose deploy deletes files it did not ship. A salon's photos ask the same questions; what is
new is that there are several, in an order the owner chooses, and that a photo carries meaning (it is not decorative
beside a name), so it needs words for people who cannot see it.

## Decision

- **The photos live in the database**, in a new tenant-owned table `salon_photos` (`SalonPhoto`: content type, bytes,
  description, sort order, `UpdatedAt`; UUIDv7 id), with the forced `tenant_isolation` policy every tenant table
  carries (ADR 0002) and a foreign key to `tenants`. The gallery is read without the bytes
  (`ISalonPhotoService.ListAsync`: id, description, version).
- **The same rule for the file.** `PictureRules` (ADR 0100): JPEG, PNG or WebP told by the first bytes, at most 512 KB,
  never resized or re-encoded; the file name and the browser's content type are never read; the log carries ids and
  sizes only. There is no check on pixel dimensions, as for staff and service pictures: the page fixes the shape.
- **At most eight photos** (`SalonPhotoRules.MaxPhotos`). Each needs a **description** of at most 150 characters
  (trimmed, kept on one line), which is its alt text on the page. Required, so the gallery is never a row of unnamed
  images. A full gallery shows a sentence instead of the form; a post that arrives anyway is refused in words.
- **Order is a number 1 to n without gaps.** A new photo goes last; "Move up" and "Move down" swap a photo with its
  neighbour (`SalonPhotoRules.Move`, pure and unit tested); removing closes the gap. Plain buttons, no drag library and no
  script. The first photo's "Move up" and the last one's "Move down" are shown switched off so the buttons stay in line.
- **One salon's changes queue up.** Adding, moving and removing take a transaction-scoped Postgres advisory lock on the
  salon's gallery (`pg_advisory_xact_lock(117, <four bytes of the tenant id>)`): there is no row that stands for "the
  gallery", and an empty gallery has no photo row to lock. Without it two tabs could both count seven and both add an
  eighth and a ninth (an integration test runs six adds at once and failed without the lock). Two salons whose ids share
  those four bytes only ever wait for each other.
- **A slice for the owner, a slice for the address.** `Settings/SalonPhotos` takes `POST
  /admin/settings/about-us/photos`, `…/photos/{id}/move` and `…/photos/{id}/remove`, behind `Settings.Manage` (owner
  only, like the tab) and anti-forgery (ADR 0106); another salon's id is a 404. The form sits on the "About us" tab
  through the `SalonPhotosForm` view component, below the words form, and every answer goes back to
  `#salon-photos` with its confirmation or refusal under keys of its own, so the tab's own "saved" message never shows
  twice. The addresses and keys are named once in `SalonPhotoForm` (Web.Framework), since neither slice may reference
  the other. `Booking/ShowSalonPhoto` serves `GET /salon-photo/{id}?v={version}` with exactly the answer of a staff or
  service picture: through the tenant filter, the stored content type, `nosniff`, `default-src 'none'; style-src
  'unsafe-inline'; sandbox`, `immutable` under the current version and `no-cache` with an ETag otherwise (`private`
  for a signed-in user). A salon's photo is always for visitors, so there is no "inactive" case.
- **On `/about`** the photos come under the introduction and the way to book, headed "Photos", in the owner's order.
  On a phone they are a row that scrolls sideways and snaps (`scroll-snap-type: x mandatory`), each photo 80% of the
  width so the next one peeks in; from `sm` up they are a grid of three. Each is a 4:3 tile, cropped with
  `object-cover`, with `width`/`height` in the markup (no jump), `loading="lazy"`, and wrapped in a plain link to the
  photo itself, so a tap opens it whole in the same tab. No script, no lightbox. With no photos the page has no
  section and no heading at all.

## Data

- Salon photos are not personal data of a client: they show the salon. Client erasure and the copy a client may ask for
  (ADR 0062) do not touch them; the salon's own export (ADR 0051) is figures and CSVs and leaves pictures out, as it
  does for staff and service pictures. A salon should still not upload a photo of a client without their consent; the
  bytes are stored as uploaded (no EXIF stripping, ADR 0088).
- Removed means deleted: the row and its bytes go in the same statement; there is no history. A copy a browser cached
  under its versioned address stays in that browser.
- The hosted database grows by at most 8 × 512 KB = 4 MB per salon, usually far less. Backups carry the photos.
- The demo seeder is unchanged: no photos are seeded and no image files are added to the repository.

## Consequences

- A photo straight from a phone camera (2–8 MB) is refused with the sentence that names the limit, the known weak point
  of "no resize" (ADR 0088). For a gallery this bites harder than for a face: a 512 KB JPEG is still a sharp 1600 px
  wide photo, but the owner has to make it. Shrinking in the browser before upload (a canvas in a module script) is the
  first thing to revisit, and would serve all three kinds of picture.
- A description cannot be edited in place; remove the photo and add it again. An edit form per photo is a small
  follow-up if owners ask.
- Additive migration `SalonPhotos`: one table, its tenant index, an index on `(tenant_id, sort_order)`, the foreign key
  to `tenants` and the row-level-security policy. Rollback: `Down` drops the policy and the table; the photos are lost
  and nothing else refers to them. The code before this change never reads the table, so rolling the code back without
  the migration is also safe.

## Alternatives considered

- **A unique index on `(tenant_id, sort_order)` instead of the lock**: it would catch two adds at once, but a swap of
  two places in one statement trips a non-deferrable unique index, and a deferrable one needs hand-written SQL in the
  migration; the loser would also meet an error page rather than a sentence.
- **Locking the tenant row** (the no-change update ADR 0100 uses on a service's row): it would make a salon's request
  write to the platform-level `tenants` table, which nothing else in a slice does; the advisory lock writes nothing.
- **Drag and drop to reorder**: needs script (or a library) and is hard with a keyboard and a screen reader; two buttons
  are neither.
- **A lightbox**: a script for something the browser already does when it opens an image.
- **Photos in the settings (`AboutSettings`)**: settings are small typed values; bytes there would be loaded with every
  read of the page's words.
- **Files under `wwwroot` or object storage**: rejected for the reasons in ADR 0088.

## Follow-up 2026-12-09

- **A description is edited in place.** Each photo on the tab now has its description in a field labelled by its place
  ("Description of photo 2") with its own Save: a plain form posting to `…/photos/{id}/description`
  (`DescribeSalonPhotoCommand`, `ISalonPhotoService.DescribeAsync`), behind `Settings.Manage` and anti-forgery like
  the other posts; another salon's id, or one that does not exist, is a 404. The rule is the one for adding: required,
  trimmed, every run of spaces and line breaks one space, at most 150 characters. Only the words change: `UpdatedAt`,
  and so the photo's version and its cached address, stay as they were. The change takes the gallery's advisory lock
  like the others, so an edit that meets a removal in another tab waits and then answers 404 instead of failing.
  A saved change is said in the photos' own `role="status"` line ("Description saved."), as their other answers are.
  A refusal comes back beside that photo only, with the words as typed (at most 1,000 characters of them carried
  back), the reason under the field, `aria-invalid` and `autofocus` on it. The answer travels in TempData as one
  `string[]`, because the cookie TempData serializer turns a lone string that reads as a Guid or a date into one.
  No script: `swap-part.js` swaps GET links and forms only (ADR 0103), and the tab's other forms post and come back,
  so this one does too.
- **Removing asks first**, with the back office's existing no-script confirm (ADR 0092, as on the day list's and the
  card's "Cancel" and the message editor's "Put back the standard text", `Features/Settings/MessageTemplates/Edit.cshtml`):
  "Remove" is the summary of a `<details class="confirm">`, which opens "Remove this photo? …" with a red "Yes, remove
  the photo"; a second press on "Remove" closes it and keeps the photo. Reused rather than a new pattern so the
  whole back office asks in one way; it needs no script, is reached by the keyboard (the answer is the next Tab stop)
  and the browser tells a screen reader whether it is open. No browser dialog. The post itself is unchanged; a GET of
  any photo address changes nothing.
- No migration: the table already had everything.
