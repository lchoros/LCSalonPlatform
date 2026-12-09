# 0125. A login belongs to a person, and that person has their own day

Status: Decided — owner may veto
Tier: 2 (auth/identity: who a login is, what a Staff login can read, where it lands after signing in)
Date: 2026-12-09
Issue: ADR 0009 meant "a stylist sees their own calendar"; ADR 0076 left the login↔person link out on purpose; ADR
0084 listed "my day" as not built. Meanwhile the role hint on "Add a login" promised "staff see their own day", and a
Staff login landed on the salon-wide dashboard and was refused everything else.

## Context

`StaffMember.UserId` has existed since ADR 0010 as a plain column, and nothing ever read or wrote it, so on every
salon it is null. A Staff-role login has `Bookings.Manage` only: the diary, the calendar and the client pages need
`Clients.View`, the rota and time off need `Staff.Manage`. So the person who does the work had no way to see the work
booked with them.

## Decision

- **The link is `staff_members.user_id`**, set by the owner (`Settings.Manage`) on "Add a login" and on the login's own
  page: "This login belongs to: — nobody — / each active person". The team list says "Belongs to Anna" under a
  linked login. Through `IStaffLoginService` in `Salon.Services` (the forms, the list, the landing, the menu and My day
  all ask it; no slice references another).
- **One login ↔ at most one person.** A person holds at most one login by having one column. A login holds at most
  one person by the service (linking a login to Ben lets go of Anna in the same transaction) and by an **additive
  unique filtered index** `ix_staff_members_tenant_id_user_id` on `(tenant_id, user_id) WHERE user_id IS NOT NULL`
  (migration `StaffMemberLoginLink`). A person who already belongs to another login is shown on the form with that
  login's name and cannot be picked; a forged post is refused by the handler: "Anna already has a login: Sam. Unlink
  it there first." The owner unlinks first rather than the link moving silently, because moving it would take a day
  away from somebody without telling them.
- **Only active people count.** The forms offer active people only; a person turned off is refused as not found; a
  link to somebody turned off reads as no link everywhere. The row keeps the value, so turning the person back on
  revives the link unless the login has been given to somebody else meanwhile (that clears the old row).
- **A login turned off lets go of its person**, in the same save, whatever the form says: the person is free at once
  for a new login (somebody leaves, somebody joins on the same chair). Turning the login back on does not bring the
  link back; the owner picks the person again on the same page. Logins are never deleted (ADR 0076), so there is no
  removal case.
- **Tenancy.** Everything goes through the tenant filter, never around it. Another salon's login id or person id is
  refused with 404, in both directions, and nothing else in the request is applied (the link is checked before the
  role, the password or the state change; on "Add a login" before the login is created).
- **Who am I, per request, not in the cookie.** `ICurrentStaffMember` (Web.Framework, scoped) reads the `sub` claim of
  the signed-in user and asks `IStaffLoginService` for the active person whose `user_id` it is, once per request
  however many places ask. No claim was added and the cookie is unchanged, so a link the owner adds, changes or
  removes applies on that person's very next request without signing them out; a change of person therefore does
  not rotate the security stamp.
- **My day, `/admin/my-day`** (slice `Features/Staff/MyDay`), GET only, for any login with `Bookings.Manage` (every
  role) that belongs to a person — the owner who also cuts hair has one too. No new permission.
  - The person comes **only** from the link: the query has no person field, the action has only `date`; extra query
    values are ignored and `/admin/my-day/{id}` is 404.
  - It shows that person's visits that start on the day in the salon's zone and were not cancelled, in time order:
    time, length, service, status and **the client's first and last name**. No phone, email, notes, health notes,
    prices or link to the client card. A login that holds `Clients.View` (as the dashboard decides it, ADR 0084) gets
    each row as a link to the visit's card, which holds the rest under that page's own rules.
  - **Confirmed by the owner on 2026-12-09:** the full name is shown to the person treating the client, on their own
    visits only. The salon-wide dashboard keeps hiding names from the Staff role exactly as ADR 0084 decided.
  - Previous day, next day and today, **14 days back and 60 ahead** of the salon's today; an address beyond the
    window shows its edge, which has no arrow further; an unreadable date is today.
  - Below the day, read only: the person's rota for each day of that week (Monday to Sunday) with any time off on it,
    and their time off that has not ended yet (ten listed, then "and N more"). The reason typed for time off is the
    salon's note and is not shown.
  - A login that belongs to nobody gets a 200 page: "Your login is not linked to a person yet. Ask the salon's owner
    to link it in Settings → Team.", with a way back to the dashboard.
- **The way in.** "My day" sits under "Dashboard" in the side menu and on the phone's bottom bar, for a linked login
  only (a view component asks `ICurrentStaffMember`; the layout holds no query, ADR 0043).
- **Where a login lands: the dashboard, for everybody** (changed by the owner on 2026-12-09). The first version sent a
  Staff login that belongs to a person to `/admin/my-day` after signing in. The owner chose the dashboard instead, so
  every role lands on `/admin` as before ADR 0125, linked or not; My day is one tap away in the menu and the phone's
  bar. `LoginController` is back to what it was: it asks nothing about the link, a safe local return address is
  followed, and opening the sign-in page while signed in goes to the dashboard.
- **The role hint tells the truth** in both languages: a manager can do everything but the salon's settings (the
  messages to clients excepted), team logins, commission rates and erasing or exporting clients — what
  `RolePermissions` and the controllers' attributes actually grant; staff see the salon's day without names and, once
  linked, their own visits with each client's name, never contact details or money.

## Consequences

- One small query per request for a signed-in admin page (the menu asks), memoised for the request.
- The six places of a linked owner's phone bar fit 390 px (checked in the E2E walk).
- Two owners editing the same person at the same moment could both pass the "already has a login" check; the column
  ends with the later save. Owner-only, rare, and the index still guarantees one person per login.
- Rollback: revert the PR and run the `StaffMemberLoginLink` `Down`, which drops the index. Links set in the meantime
  stay in the column, unread, until the code returns; no data is lost or changed by the rollback.

## Not built

- A person's own commission or takings (money: the owner's call, ADR 0059).
- Asking for time off, editing one's own hours, or moving one's own visits.
- Marking a visit arrived or completed from My day (the page is read only; the diary's buttons need `Clients.View`).
- A week or month view of one's own visits, and a calendar feed link on the page (ADR 0038 has the feed itself).
- Linking from the Staff pages (the link is set from the login's side only).

## Alternatives considered

- A `staff_member_id` claim in the cookie: cheaper per request, but a changed link would wait for the next sign-in or a
  stamp rotation that signs the person out; the owner wants a change to apply at once.
- A foreign key from `staff_members.user_id` to `users`: ADR 0010 kept the column plain on purpose; the service checks
  the login through the tenant filter instead.
- Moving a person silently from one login to another: simpler for the owner, but it takes a day away from somebody
  without a word.
- A new `Bookings.ViewOwn` permission: every role already has `Bookings.Manage`, and "is linked" is the real gate.