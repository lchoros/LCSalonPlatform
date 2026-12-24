# 0152. A reminder that is refused is tried again

Status: Decided — owner may veto
Date: 2026-12-24
Changes ADR 0020, which never tried a reminder twice.

Since texts really go out (ADR 0142), a reminder is lost whenever the provider or the mail server is away for the minute
it is due. ADR 0020 accepted that, because a missed reminder is better than a second copy. Most failures leave no such
doubt: the provider could not be reached, or said no.

## Decision

- **Only what certainly did not go is tried again** (`SendFailure.WasRefused`): no connection, or a refusal. A time-out or
  a line that broke off may have been a sent message, and is left alone as before.
- **Per channel.** The reminder's row names the channels still owed it (`owed`). An email that went is not repeated
  because the text was refused.
- **Five tries in all**, 5, 10, 20 and 40 minutes apart, so an outage of an hour is bridged. Not in quiet hours: they are
  waited out. Not within 30 minutes of the visit, and not for a visit that was cancelled or moved since.
- **A later reminder takes the place** of one still waiting for the same visit: one message, not two.
- **At most once still holds.** What is owed is taken off the row before each try, as the row itself was the claim for the
  first. Two workers never both send, and a try that breaks off is a missed reminder.
- A provider that did not answer used to end the salon's whole pass, because its time-out looked like the task being
  stopped. The other clients now get their reminders in the same pass.

## Consequences

- A number that Twilio refuses for good is asked for five times instead of once. Twilio does not charge for a refusal.
- Whether a text that Twilio accepted reached the phone is still not known; that needs its delivery reports, a public
  address for Twilio to call and so a decision of its own.

## Migration and rollback

Additive: `owed`, `attempts` and `retried_at` on `appointment_reminders`. Existing rows owe nothing, so no old reminder is
sent after the upgrade. Rollback: the previous version ignores the columns.
