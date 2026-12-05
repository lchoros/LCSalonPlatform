# 0100. A picture for a service, and a bigger demo team

Status: Decided — owner may veto
Date: 2026-11-28
Issue: the owner, 2026-11-28 — "can you add real service miniatures, and for some employees; also seed more employees …
real photos; maybe leave some without photos and leave as it is"

## Context

Every row of the public list of services (`/book`, ADR 0094) starts with a round letter, `.service-dot`, which ADR 0080
called a stand-in "until photos exist". Booksy shows a small picture there, and a list of sixty services reads faster
when a few of them have one. Staff faces already exist (ADR 0088) and answered the hard questions once: where the bytes
live on a host whose deploy deletes files it did not ship, how a file is judged, how it is served without becoming
anything but an image, how a browser may cache it. A service's picture has the same questions and the same answers.

The demo salon had three people. With one person per kind of work the "who with" picker barely changes from one
service to the next, which hides what the picker and the overrides of ADR 0018 are for. No stock photos could be
downloaded in this session, so the demo must work without pictures and take them when somebody adds them.

## Decision

- **The picture lives in the database**, in its own tenant-owned table `service_photos` (`ServicePhoto`: service,
  content type, bytes, `UpdatedAt`), one row per service (unique index), cascading with the service, with the forced
  `tenant_isolation` policy every tenant table carries (ADR 0002). Lists ask `IServicePhotoService.VersionsAsync` —
  two small columns, never the bytes — so `/book` and the admin list make one extra small query each.
- **One rule for every uploaded picture.** The checks of ADR 0088 (JPEG, PNG or WebP told by the first bytes, at most
  512 KB, the version is `UpdatedAt` in Unix milliseconds) moved to a neutrally named `PictureRules` in
  `Salon.Core.Pictures`; `StaffPhotoRules` keeps its name and members and delegates, so staff behaviour and its tests are
  unchanged. The cache rule moved the same way to `PictureCaching` in `Salon.Web.Framework.Ui`, used by
  `StaffPhotoAddress` and the new `ServicePhotoAddress`. A replacing picture is stamped strictly later than the one it
  replaces (`PictureRules.NextStamp`), so an address is never reused.
- **Upload and removal are their own slice**, `Catalog/SetServicePhoto` (`POST /admin/services/{id}/photo` and
  `…/photo/remove`), behind `Catalog.Manage` (what the service edit page asks) and anti-forgery. Its form sits on the
  service edit page through the `ServicePhotoForm` view component and answers by redirecting back there with a
  confirmation or the reason the file was refused, in the salon's language.
- **Serving is a public GET**, `Catalog/ShowServicePhoto` at `/service-photo/{serviceId}?v={version}` on the salon's
  host, with exactly the answer of a staff photo: through the tenant filter (another salon's id is a 404), a visitor
  only gets the picture of an **active** service (a switched-off service's picture is for signed-in users of the salon,
  `private, no-cache`), the stored content type, `nosniff`, `default-src 'none'; style-src 'unsafe-inline'; sandbox`,
  immutable caching under the current version and `no-cache` with an ETag otherwise.
- **Where clients see it.** On `/book` the round letter of a row becomes the picture — the same 32 px circle,
  `object-cover`, `alt=""` because the name is beside it, `loading="lazy"`, width and height in the markup. A row that
  groups options of one service takes the picture of the first option that has one. A service without one keeps its
  letter exactly as before. The "More" sheet shows the picture larger (240 px, rounded square) above the name and the
  text. The admin list of services shows a 40 px thumbnail beside the name. The time page, the details page, the
  mobile API and the apps are unchanged.
- **Six demo people.** Anna, Tom and Priya stay as they were; Ella Morgan (junior stylist, Saturday and Sunday 9–17),
  Marek Nowicki (second barber, Wednesday to Saturday 12–20) and Grace Okafor (brows and lashes, Tuesday, Thursday and
  Saturday 9:30–16:30) join them. Each of the three does a part of the catalogue — cuts, blow-dries and children; men's
  hair and the boy's cut; brows, lashes and waxing — and is marked "does not offer" for the rest through the existing
  overrides, so the picker shows different people for different services. The E2E walks keep their three people: the
  fixture adds Anna, Tom and Priya itself before the seeder runs, because many walks count three columns or faces.
- **Demo pictures by name, none required.** The seeder asks `IDemoPhotoSource` for `staff-{slug}.jpg` per person and
  `service-{slug}.jpg` per service (for an option, its own name first, then the title the options share). The default
  source reads files embedded from `Salon.Services/Seeding/Photos/*.jpg` (the folder holds only a README today). Every
  file goes through the photo services, so a file that breaks the rules is skipped with a warning. Pictures are only
  given to the people and services the seed creates in that call: an existing demo salon is never re-seeded, and a
  team the seed adds to a salon without staff comes with its faces.

## Consequences

- The database grows by at most 512 KB per service; the demo catalogue has 66 services. Backups carry the pictures.
- A picture straight from a phone camera is refused with the sentence that says the limit, as with staff photos; the
  shared weak point of "no resize" (ADR 0088) now covers both.
- A picture of a service is not personal data, but the upload is user content: the file name and the browser's content
  type are never read, and the log carries ids and sizes only.
- Additive migration `ServicePhotos`: one new table, its tenant index, the unique service index, two foreign keys
  (cascade to `services`, restrict to `tenants`) and the row-level-security policy. Rollback: `Down` drops the policy and
  the table; the pictures are lost and nothing else refers to them. The code before this change never reads the table,
  so rolling the code back without the migration is also safe.
- A local database seeded before this change keeps its three people and gets no pictures; drop and recreate the demo
  salon (or the database) to see the six and any pictures added later.

## Alternatives considered

- **Reusing `StaffPhotoRules` by name for services**: the name would mislead the next reader; a neutral class with the
  staff name kept as a thin alias changes nothing for staff.
- **One generic `photos` table keyed by owner kind and id**: one table fewer, but no foreign key, so no cascade and no
  database-level guarantee the owner exists.
- **Files under `wwwroot` or object storage**: rejected for the reasons in ADR 0088.
- **The bytes on the services row**: every service query would have to avoid the column.
- **Committing stock photos now**: none could be fetched and checked for a licence in this session; the convention
  lets the owner drop free-to-use pictures in later without a code change.
- **Giving an existing demo salon the pictures when it has none**: it would also put faces on a salon's own people who
  happen to share a demo name (the E2E salon does), so pictures follow only what the seed itself creates.