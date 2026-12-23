# 0136. Other kinds of business on Bookleo (massage, physiotherapy, golf)

Status: Parked by the owner (2026-12-23: "i mean golf massages for now"). Kept as the written direction for when he picks the first non-salon customer; nothing is built before then
Date: 2026-12-23
Issue: the owner, 2026-12-23: **"we need to be able to add, extend booking system later e.g. golf centers etc but we
still want to use bookleo but we want to be able to easy extend things ... or physiotherapist massages"**, and **"if it
does not make sense to extend then let me know but it should be good enough"**.

## Context

Bookleo is built for salons. The model is: a tenant (the business) with locations, staff members, services (a duration
and a price), clients and appointments. Availability is worked out per staff member (`StaffAvailabilityInput`): their
working hours minus their busy time. Around that sit online booking with an SMS code, deposits and no-show fees,
reminders, the waitlist, the till and cash-up, reports, imports and the client app.

Most of that is not specific to hair. What is specific:

- **The words.** "Salon", "stylist" and the starter services appear in resource strings. The strings already all go
  through `ILocalizationService` keys (CLAUDE.md rule 6), so this is a lookup problem, not a search through views.
- **Only people are bookable.** A visit needs one person and nothing else. Chairs, basins and rooms are not modelled
  (ADR 0135, "The client and the room"); "resources" has been on the v1.1 list since the plan was written.
- **One client per visit.** No group size, no capacity.
- **The code is called `Salon.*`.** Namespaces, projects, tables.

## What each kind of business needs

| | Massage / beauty therapy | Physiotherapy | Golf |
|---|---|---|---|
| Book a person | yes | yes | lessons only |
| Book a room or a bay | treatment room | treatment room | bay, simulator, tee time (often with no person) |
| Several people at once | couples massage: 2 therapists, 1 room | rarely | 1–4 players on one tee time or bay |
| Health or client notes | intake questionnaire | **clinical notes** (health data) | none |
| Courses and packages | packages of 5 or 10 | a course of 6 sessions, first assessment longer | memberships, bundles of hours |
| Price | per service | per service; insurance invoices with a registration number | **by time of day** (peak/off-peak), member vs visitor |
| Fits today's model | **about 90 %** | **about 75 %** | **about 50 %** (bays and simulators); a full golf club tee sheet much less |

## Is extending worth it? (the honest answer)

- **Massage, beauty therapy, nails, brows, barbers: yes, and cheaply.** They are already the same business as a
  salon: a person, a service and a time. A massage business can sign up today if it does not need rooms. With
  per-kind words and rooms, it is a full fit. This is the obvious second market.
- **Physiotherapy, osteopathy, sports massage clinics: yes, with one big piece.** Booking is the same. The cost is
  clinical notes: health data is special-category data under UK GDPR (Article 9), which needs stronger access control,
  an audit of who read what, encryption and a data protection impact assessment. That is a Tier 2 module of its own,
  not a tweak. Without clinical notes (a clinic that keeps notes elsewhere), physio fits as well as massage does.
- **Golf: only part of it.** Driving-range bays, golf simulators and lessons with a pro fit once we have resources,
  capacity and pricing by time of day. A golf *club's* tee sheet (members, handicaps, competitions, ballots, green
  fees, buggies) is a different product with specialist competitors. **We should not try to be that.** If golf comes,
  it should be "indoor golf, simulators and range bays", which looks like a salon with rooms and no stylist.

So the answer is: extending makes sense, and the same work (resources, capacity, words per kind) serves all three.
Golf clubs are the one place where it does not make sense.

## Decision (the direction, for when it starts)

1. **One platform, one codebase, one brand.** Every kind of business is a Bookleo tenant. No fork, no second app.
2. **A tenant has a kind of business** (`Salon`, `Beauty`, `Massage`, `Physio`, `Golf`, `Other`), chosen at sign-up
   and changeable in Settings. The kind only sets **defaults**: words, starter services, and which modules are on. The
   core never branches on it (`if kind == Golf` is not allowed in a slice). Behaviour differences are settings and
   modules, so a salon can also turn on rooms or packages if it wants them.
3. **Words per kind through the localization keys.** The lookup tries `<key>@<kind>` first, then `<key>`. For
   example, "Staff" becomes "Therapists", "Practitioners" or "Coaches", and "Salon" becomes "Studio", "Clinic" or
   "Centre". The salon wording stays the default, so nothing changes for salons. Both languages, as always.
4. **Resources become bookable next to people.** This is the one real engine change, and the existing "resources" item
   in v1.1. A service needs **people (0, 1 or 2) and resources by type (room, bay, chair, basin)**, and availability is
   the time when all of them are free:
   - salon: 1 person (a chair if the salon wants it);
   - massage: 1 person and 1 room; couples massage: 2 people and 1 room;
   - golf bay: 1 bay and no person; lesson: 1 coach and 1 bay.

   It goes behind `IAvailabilityService` and the visit plan, like ADR 0135's gaps. With no resources set up, the
   results are exactly as before, held by property tests. The double-booking guarantee gains an exclusion rule per
   resource in the database (Tier 2, like ADR 0135 step 2).
5. **Capacity.** A resource or a class can take N people, and a booking holds a party size (a tee time for 4, a group
   class of 8). Default 1, so nothing changes for salons.
6. **Kind-specific features are modules behind a setting or plugins**, in the existing plugin pattern:
   - courses and packages (useful to salons too);
   - pricing rules by time of day and member price;
   - intake forms (the v1.1 "consultation forms");
   - clinical notes for physio (Tier 2, its own ADR with a DPIA);
   - insurance invoices.
7. **Code names stay `Salon.*`.** Renaming projects, namespaces and tables costs a lot, risks a lot and changes
   nothing anyone sees. Customers see "Bookleo". New shared concepts get neutral names (`Resource`, `BusinessKind`,
   `PartySize`), not salon names.

## What we do now (cheap, keeps the door open)

- New shared strings and new concepts use neutral words where a neutral word reads naturally. Salon words stay where
  they are, because they are right for salons and the per-kind lookup will cover them later.
- No slice works out free time by itself. Everything goes through `IAvailabilityService`, so resources can be added
  in one place.
- A PR that adds a booking rule asks: "would this still be right for a treatment room or a golf bay?" If not, the rule
  is a setting, not a constant.
- Nothing else. No kinds, resources or golf are built before there is a customer, so the salon product is not slowed
  down.

## Order when it starts

1. Kind of business and words per kind (Tier 1). Massage and beauty businesses can then sign up.
2. Resources in availability and the database rule (Tier 2: an altering migration on the double-booking rule).
3. Capacity and party size (Tier 1, additive).
4. The first module the first customer needs: rooms for massage, pricing by time for golf bays, clinical notes for
   physio (Tier 2).

Rough size, each a few small PRs as usual: step 1 about a week, step 2 two to three weeks (the most careful one),
step 3 about a week, step 4 depends on the module.

## Consequences

- One product grows into neighbouring markets without a rewrite. Most of what is built for salons (booking, deposits,
  reminders, till, reports, the app) is reused as it is.
- Resources and capacity are real engine work, but salons get them as well (chairs, basins, group classes), so the work
  is not wasted if no golf customer ever comes.
- We say no to golf-club tee sheets and to running clinical records before the GDPR work is done.
