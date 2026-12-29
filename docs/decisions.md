# Owner's decisions

What the owner has decided about the product, in one place. **Read this before designing or changing a feature.** Where
an older ADR or a line in `PLAN.md` says something else, this page wins. The ADRs say how a thing is built and why.

How to keep it: when the owner decides something, change the line here in the same day and give the date. Replace a line
that no longer holds; git keeps the old one. A question the owner has not answered stays under "Open", with what the
product does meanwhile.

## Client accounts and sign-in
| Decision | Date | State |
|---|---|---|
| A client has a normal account: **email and password**, or **Google**. | 2026-12-28 | Both built, both off on the live site until the owner says so (ADR 0159, ADR 0163). |
| The **6-digit code by email is asked once**, to confirm the address when the account is made, and again for a forgotten password. **Not at every sign-in.** | 2026-12-28 | Built (ADR 0159) |
| Changing or cancelling a visit needs its client signed in; the link alone is not enough. | 2026-12-24 | Built (ADR 0154) |
| Booking codes go by email. A text only when the number is already on another client's card. | 2026-12-24 | Built (ADR 0149) |
| A new client holds at most two upcoming online visits until the first has been. | 2026-12-24 | Built (ADR 0149) |

This replaces "passwordless, no account to create" of ADR 0083, and the emailed code as the way to sign in each time of
ADR 0153. A guest can still book with a code and no password: that is how it works today, and the owner has not asked to
change it. Staff logins are separate and already have passwords (ADR 0009, ADR 0145).

## Messages
| Decision | Date | State |
|---|---|---|
| A booking is confirmed by email only; by text when the client has no address or the salon asks for both. | 2026-12-24 | Built (ADR 0150) |
| Twilio is the first real text message provider. | 2026-12-23 | Built (ADR 0142), chosen by a setting |

## Booking
| Decision | Date | State |
|---|---|---|
| Several services in one booking: built, but switched off for now. | 2026-12-08 | `Features:SeveralServices`, off |
| The desk may book less than 60 minutes ahead. The notice a salon asks for is for online booking. | 2026-12-28 | Built (ADR 0160) |
| "No-show" asks first, and can be undone the same day. | 2026-12-28 | Built (ADR 0161) |
| When somebody leaves the team, one page shows both their login and their future visits. | 2026-12-28 | Built (ADR 0162) |
| A client can ask for a cancellation or their money back, and how long before the visit it is decides (the owner's example: two weeks). | 2026-12-28 | Built, waiting for the owner to merge (ADR 0173). In time: the whole deposit goes back. Late: the salon decides. The salon sets up to 60 days. |

## Scope
| Decision | Date |
|---|---|
| Hair and beauty salons only; no other kinds of business. | 2026-12-23 |
| England and English first. Polish text is kept beside every English one, without extra work on it. | 2026-11-15 |
| A product for every salon: a setting with a safe default rather than a change for one salon. | 2026-12-23 |
| No connection to a salon's own Stripe or PayPal account for now. | 2026-11-18 |

## Open: waiting for the owner
Nothing at the moment.
