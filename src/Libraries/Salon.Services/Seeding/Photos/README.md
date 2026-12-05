# Demo pictures (ADR 0100)

The demo seed (`DemoSeeder`) gives a staff member or a service of the demo salon a picture when a file with the
right name is in this folder. Every `*.jpg` here is embedded in `Salon.Services` at build time; this README is not.

## Names

- A person: `staff-{slug}.jpg`, the slug made from the display name — `staff-anna-kowalska.jpg`.
- A service: `service-{slug}.jpg`, the slug made from the service's name — `service-brows04-brows-lamination.jpg`.
  For options of one service (variants) the name of the option is tried first, then the title they share, so
  `service-hair-women-14-keratin.jpg` gives every Keratin option the same picture.
- The slug: lower-case letters and digits, every other run of characters one hyphen, none at either end, accents
  dropped (`DemoPhotoNames.Slug`). The seed logs nothing for a missing file; the unit tests list the exact names.

## The files

- **Free to use publicly.** The repository is public and the pictures are shown on the booking page: only pictures
  whose licence allows that (your own, or a free licence that permits commercial use without attribution).
- **400 × 400 JPEG, under 512 KB.** The same cap as an upload (`PictureRules`); a larger file is refused and the
  seed goes on without it.
- **Not every person or service needs one.** A missing file means the letter circle, exactly as today.

The seed only adds pictures to the people and services it creates itself, so a demo salon that already exists is
not touched; drop and recreate the local database to see new pictures.