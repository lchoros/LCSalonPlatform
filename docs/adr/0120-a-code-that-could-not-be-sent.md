# 0120. A code that could not be sent

Status: Decided — owner may veto
Date: 2026-12-09
Issue: seen 2026-12-09 in a live run of the mobile app against a local host with Mailpit not running: `POST
/api/v1/booking/start` and the web's details form answered 500 ("Something went wrong" in the app).

## Context

Every flow that proves a number texts a six-digit code through `ISmsSender` while the client waits on the page. The
Log provider (`Salon.Plugin.Sms.Log`) writes the text to the log and then mirrors it by email; with the mail server
down that copy throws, the exception left the service, the pipeline rolled the transaction back and the client got the
error page. On the hosted pilot the copy goes through real SMTP, and at M3 a real gateway sits behind the same
interface: any of them can fail for a moment, and a client must not see a crash page for it.

Where a client-facing code was sent and a sender failure escaped (all through the shared command pipeline):

| Flow | Page / endpoint | Service call |
|---|---|---|
| Booking, web | `POST /book/{service}/details` (`Features/Booking/EnterDetails`) | `PublicBookingService.StartAsync` |
| Booking, app | `POST /api/v1/booking/start` (`Features/Api/Booking/StartBooking`) | the same command and service |
| "My bookings" text-code sign-in | `POST /my-bookings/sign-in` (`Features/ClientPortal/RequestCode`) | `ClientPortalService.RequestCodeAsync` |
| Waitlist, web | `POST /book/{service}/waitlist` (`Features/Booking/JoinWaitlist`) | `PublicWaitlistService.StartAsync` |

There is no "send the code again" action: a client asks for a new code by posting the form again, which is the same
start. Signed-in booking (ADR 0102) sends no code. Confirmations, reminders and waitlist offers go through the outbox
or jobs, which retry; they are out of scope and unchanged, as are the providers, the outbox and its retry policy.
The emailed personal link (ADR 0113, `RequestLink`) is email, not a text code, and is not changed here.

## Decision

- **Texted first, stored after.** Each of the three services renders the text and hands it to the provider before it
  adds the `phone_verifications` row. A text the provider could not take therefore leaves nothing behind: no row that
  the code page would wait on, nothing counted against the number's three codes an hour (the count is of rows), no
  client card and no appointment (none was ever made before the code is proven: the slot is only booked when the code
  is right). The pipeline's transaction is rolled back as before, so nothing else written in the request stays either.
  The other order (store, then send, then delete on failure) was rejected: it needs a second write in a failure path
  and depends on the rollback to be clean.
- **One helper, one exception.** `VerificationCodeTexts.SendCodeAsync` (internal, `Salon.Services.Booking`) wraps the
  provider call. Anything the provider throws, except a cancellation of the client's own request, becomes
  `VerificationCodeNotSentException` (flow and the provider's exception type name only). A provider that times out on
  its own (`TaskCanceledException` without the request being cancelled) counts as not sent; a client who went away
  stays a cancellation.
- **Logged once, nothing personal.** The helper writes one warning: tenant id, provider, flow (`Booking`, `Waitlist`,
  `ClientPortal`) and the exception's type name. Not the exception itself: a provider's message may name the number,
  and the code is in the text, so the new exception does not carry the provider's exception either. The command
  pipeline's generic "{Request} failed" warning still appears beside it, as for every refused command (rate limit,
  validation); it carries only the new exception's own message. The Log provider's `SMS to {To}: {Body}` line is that
  provider's business and is unchanged.
- **The developer still hears of it.** The error page used to raise a developer alert (ADR 0093); a handled failure
  no longer reaches it, so the reply raises "A verification code could not be sent" through `IDeveloperAlerts` (flow,
  path, request number, error type; grouped per hour as every alert is).
- **Web pages.** Each of the three controllers catches the exception, puts the sentence in the form's model-level
  summary (`role="alert"`, already on each form), keeps every field as typed and answers **503 with `Retry-After: 30`**
  (`CodeNotSentReply` in `Salon.Web.Framework/Booking`). The button works again at once.
- **Booking API.** `BookingApiControllerBase` turns the exception into the API's existing refusal shape for every
  action, so the API slice is unchanged: **503**, `Retry-After: 30`, body
  `{"code":"tooManyCodes","message":"We could not send your code just now. Please try again in a moment.","fields":null}`
  (in the salon's language). The contract (`Salon.Api.Contracts`, docs/mobile/BOOKING-API.md) has no word for "could
  not send"; adding one is a contract change and is left to the owner. `tooManyCodes` is the only existing word whose
  handling in the app is right ("show the message, keep the form, let the client press again"); `validation` would
  look for fields, `slotTaken` would send the client back to the times. The status tells it apart from a real 429.
- **Wording.** `Booking.Public.CodeNotSent`: "We could not send your code just now. Please try again in a moment." /
  "Nie udało nam się teraz wysłać kodu. Spróbuj ponownie za chwilę."

## Consequences

- A client whose code could not be sent stays where they were and tries again; the second press texts a code and the
  flow goes on as before. Integration tests cover each flow with a provider that refuses once, the rows left behind,
  the three-an-hour count and the Polish wording; an E2E walk on a 390 px phone covers "fails once, then books".
- The per-address limit of the pages (`SmsCodeRateLimit`, ten posts an hour) still counts the failed post: it is
  checked before the action runs and is there against abuse; a client who meets an outage spends one or two of ten.
- "My bookings" tells nobody which numbers the salon knows (ADR 0083): a number without a card is never texted, so it
  cannot fail to be, and goes to the code page as always. While the provider is failing, a number with a card gets the
  "try again" sentence instead. That difference already existed (an error page instead of the code page); the sentence
  only makes it polite. Hiding it would mean telling a real client their code was sent when it was not, which is worse.
  Owner may veto in favour of that.
- Should the app want to tell "wait an hour" from "try again in a moment" by word rather than by status, the contract
  gains one word (`codeNotSent`) and `BookingApiControllerBase` sends it; nothing else changes.

## Rollback

Revert the commit. No migration, no setting, no new dependency.
