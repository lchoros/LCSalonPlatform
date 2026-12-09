# 0121. Photos are made smaller in the browser before they are sent

Status: Decided — owner may veto
Date: 2026-12-09
Issue: a photo straight from a phone camera (2–8 MB) is refused by every picture form, which accepts at most 512 KB

## Context

Staff faces (ADR 0088), service pictures (ADR 0100) and the salon's photos (ADR 0117) all follow `PictureRules`: a
JPEG, PNG or WebP of at most 512 KB, judged by its bytes and stored as sent. The cap keeps the booking page light and
the server free of image code. But the photo a salon owner has is the one on their phone, and that is several
megabytes; today they are told to make it smaller somewhere else, and they will not. The server's rule stays: it is
the safety net, and it is what a browser without script meets.

## Decision

- **The browser does the shrinking**, in one plain ES module, `wwwroot/js/shrink-picture.js`, loaded in the `Scripts`
  section of the three pages that carry a picture form (the staff edit page, the service edit page, the "About us"
  tab). No library, no bundler, no inline script, no server-side image processing.
- **An input opts in** with `shrink-picture="Face|Service|Gallery"` and `shrink-status="<id>"`, read by
  `ShrinkPictureTagHelper` (Web.Framework). It writes data attributes: the cap (`PictureRules.MaxBytes`), the longest
  side (`PictureRules.LongestSide(PictureUse)`), the id of the line under the input, and the words of that line from
  the resource files (`Common.Picture.*`, en-GB and pl-PL). The script holds no number of its own and no text.
- **Sizes**, the longest side after shrinking:
  - a face: **640 px**. It is shown in a circle of at most 80 CSS pixels; three times that for a sharp phone screen is
    240, and 640 leaves room should a face ever be shown larger.
  - a service picture: **960 px**. Its largest place is the 240 px picture in the service's sheet; three times that,
    rounded up.
  - a salon photo: **1600 px**. A client may tap it to open it whole, on a phone (1170 device pixels across) or a laptop.
- **What the script does**, only when the chosen file is over the cap: decodes it with
  `createImageBitmap(file, { imageOrientation: 'from-image' })`, or, where that is missing or refuses, through an
  `<img>` (every current browser turns an image by its EXIF orientation, and draws it turned); scales it so its
  longest side is at most the size above (never up); draws it on a canvas on white; encodes JPEG at 0.85, then 0.75,
  then 0.65; if none fits under the cap, the side goes down by a fifth and the qualities are tried again, down to
  320 px. The first copy that fits replaces the file in the same input (`DataTransfer`), named like the original with
  `.jpg`, so the form posts as it always has. A file already under the cap is never touched: it reaches the server byte
  for byte as chosen.
- **Kinds of file**:
  - a large JPEG or WebP: made smaller as above.
  - a large PNG, with or without see-through parts: **flattened on white** and sent as a JPEG. A picture's places in
    the product are light backgrounds, so white is what a clear part would show anyway; refusing it instead would leave
    the owner with the very job this removes. A PNG under the cap keeps its transparency, being untouched.
  - HEIC (an iPhone's own format): the `accept` list names JPEG, PNG and WebP only, and iOS hands such an input a JPEG
    copy; a browser that can read HEIC (Safari) would shrink it like any other; one that cannot (Chrome on a desktop)
    leaves the file as chosen and the server refuses it as today.
  - a file the browser cannot read (a renamed document, a damaged file) and any other failure (no canvas memory, no
    `DataTransfer`): **the original stays in the input** and the server answers as it does today. The script never
    empties an input the owner filled.
- **While it works**, the form's submit buttons carry `aria-busy="true"` and `aria-disabled="true"` (styled as held),
  and the line under the input, a `role="status"` region named in the input's `aria-describedby`, says "Making the
  photo smaller…". A press in that time is held (the `submit` event is stopped) and carried out with the same button
  once the copy is in place, so the form can never post half-way. Afterwards the line says "Photo made smaller: 4.1 MB
  → 380 KB." (sizes in the page's language), or nothing when the file was kept. `data-shrink-state` on the input
  (`working`, `shrunk`, `kept`) is what the tests wait for.
- **The hints** under the three inputs now say a photo straight from a phone is fine and is made smaller to at most
  512 KB as it is sent, instead of reading as a job for the owner. The refusal sentences are unchanged: they are now
  met only without script or when the browser could not read the file.

## Privacy

Drawing a photo on a canvas and encoding it again keeps only the pixels: the EXIF data a phone writes (where the photo
was taken, the device, the time) is not in the copy. That is a gain: a large photo no longer carries its location to
every visitor of the booking page. A photo under the cap is sent as chosen and keeps its metadata, as before (ADR
0088). Nothing changes in what the server stores or serves.

## Consequences

- The proof is in Playwright (Chromium): for each form a picture over 512 KB is accepted and shown, a small one is
  stored byte for byte as chosen, and random bytes named `.jpg` stay in the input and get the server's refusal; a JPEG
  with an EXIF note to turn it a quarter is stored upright; a large see-through PNG arrives as a JPEG; a press during
  the work waits. The test pictures are drawn by the browser itself, so no file and no package are needed.
- **Not verified**: Safari on an iPhone or a Mac (the `<img>` fallback, HEIC, `DataTransfer` support), Firefox, and
  real camera files of 12–48 megapixels, whose decoding needs memory a small phone may not have; a failure there leaves
  the original and the server refuses it as before.
- Rollback: remove the three `Scripts` sections (or the attributes); the forms then behave exactly as before.
