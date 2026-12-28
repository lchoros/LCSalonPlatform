# 0166. "Send again" on every page that asks a client for a code

Status: Proposed - Tier 2 (client sign-in), the owner approves by merging
Date: 2026-12-28

A client whose code was slow had to go back and type everything again (ADR 0014, ADR 0149). Two codes were then on
their way, and typing the older one counted as a wrong try against the newer; five of those ended the booking.

## Decision

- Every code page has "Didn't get it? Send again": booking, "Get started", waitlist, a visit's owner, the account and
  forgotten password by email and by text, and the texted sign-in of "My bookings". It stays on the same page: what was
  typed, the way back and the "keep me signed in" tick are kept. An expired code is replaced on its page too.
- **One attempt, up to three codes.** The row, its id and its wrong tries stay; it gets a new code and ten new minutes.
  The code it had moves to a row of its own that counts towards the hour and can never be proven by itself. The two
  share the salt, which is random per attempt; that is how they are known to belong together, so no migration is needed.
- **An earlier code still works while it is valid.** It went to the same contact for the same thing, so it proves as
  much, and the slow email that arrives first is just what the client is looking at. Refusing it, even without counting
  a try, would send them to wait for another slow email. The right code ends the attempt for all its codes.
- **The wait is a minute**, decided by the server. With scripts the button rests until then; without, it answers how many
  seconds are left.
- The rule is in `ICodeAttempts`, once. Every service that takes a code checks it there.

## Threats considered

- *Guessing.* Five wrong tries over all codes of an attempt, and a used-up attempt gets no new code. Three codes and five
  tries are at most 15 chances in a million an hour for one contact, as before with three attempts of one code.
  The row is locked while a code is checked, so tries sent at once are all counted; before, some could be lost.
- *Flooding somebody's inbox or phone.* Three codes an hour to one contact, counted with those of every other page, and
  the limit of posts from one network address that asking for a code has. A press repeated at once sends one code.
- *Who is a client here?* The page, the wait and the limit are the same for a known and an unknown contact. Before the
  button is pressed the page counts only its own codes, so it does not tell that the address's owner asked for some. On the texted
  sign-in an unknown number costs a code of the hour and gets no text, as at the first request.
- *A contact that changed.* The code for a visit is not sent again once the card has another contact.

## Consequences

- Going back and asking from the start still makes a new attempt, on which the first attempt's code is a wrong one. Joining
  the two would let anybody who types an address use up the tries of the person who holds it.
- When the hour's codes are used up the page says so; the codes already sent still work.
- The booking API and the app have no "Send again" yet. The rules for checking a code apply to them already.
- Until a code is handed to the mail or text provider the row stays locked, so a slow provider delays a code typed in the
  same moment.

## Rollback

Revert the merge. Rows of earlier codes are dead to the code before this one and are deleted within a day.
