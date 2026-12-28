# 0163. Clients sign in with Google

Status: Proposed — Tier 2 (client sign-in), the owner approves by merging
Date: 2026-12-28

The owner decided on 2026-12-28 that a client has an email and a password, or Google (`docs/decisions.md`). ADR 0159 built
the first. Google proves the address, so nobody who comes from there types a code.

## Decision

- **A button, "Continue with Google"**, on the client's sign-in and create-account pages. It belongs to the form around
  it, so "Keep me signed in" counts for Google too. "Create account" has no such tick: a known client who starts there
  gets the short session of ADR 0083.
- **One return address for all salons.** Every salon has its own host, and Google accepts only addresses registered one by
  one. So Google knows one, `https://app.<base domain>/signin/google` (`Google:CallbackUrl` replaces it). That page signs
  nobody in and reads no code: it opens our sealed `state` and sends the browser on to that salon's host.
- **The trip.** The button posts to the salon's host, which makes a nonce and a PKCE verifier and keeps them in a sealed
  cookie (`salon.google`: ten minutes, HttpOnly, Secure, SameSite=Lax, this host, `/my-bookings/google` only). The `state`
  holds the salon, the nonce, the way back and its end. Back on the salon's host the state must be valid, for this salon,
  in time, and match the cookie; only then is the code exchanged, with the client secret and the verifier. The cookie is
  removed first, so a trip ends once.
- **Which address counts as proven.** Google must say it is verified, and must run the mailbox: a `@gmail.com` address, or
  an account with a Workspace domain (`hd`). A Google account can also carry any other address, which may have changed
  hands since. That one goes to the emailed code of ADR 0159, already filled in.
- **Whose card** is decided by the same code as ADR 0159 and ADR 0155. The card with the address is signed in. With none,
  or one without a mobile, the last page of "Create account" opens without its password field, the name filled in from
  Google. A mobile on another card is proven by text first. Number and address on different cards: the salon decides.
- **How the page knows the address is proven:** a `phone_verifications` row of purpose `ClientAccount` that is proven from
  the start and holds a hash no code can match. The proof cookie carries its id, as after a right code.
- **No password is made, and one that exists stays.** Signing in with Google signs no other device out.
- **No new package and no migration.** `IGoogleIdentity` (Salon.Web.Framework, where sign-in lives) is the only class that
  knows Google; tests put a pretend one in its place.

## The token's signature is not checked, and why

The ID token arrives in Google's answer to our own request to `https://oauth2.googleapis.com/token`, over TLS, never through
the browser. OpenID Connect Core 3.1.3.7 (point 6) allows TLS to stand for the signature in exactly this case, and Google's
guide says the same. Issuer, audience, expiry and nonce are checked. **A token that arrives any other way (a "One Tap"
button, the mobile app) must have its signature checked and may not use this code.**

## Threats considered

- *Signing a victim in to the attacker's account* with a prepared link: the state must match the cookie of the same browser.
- *A stolen code or state* (history, a log, a referrer): worthless without the verifier in the cookie, and used up at Google.
  The pages are `no-store` and `no-referrer`.
- *Open redirect.* The platform's page takes the target from the tenant it looks up by the sealed id, through the usual URL
  builder. The way back passes `SafeReturn` when it is sealed and again when it is opened.
- *Another salon.* State and cookie both name the salon, and cards are read through the tenant filter.
- *An address that is not the person's.* See "which address counts as proven". One that is on a card by the salon's typing
  mistake opens that card, as an emailed code would.
- *An address that changes hands.* Google advises to know people by its own id (`sub`), not by the address. Here the address
  is what names a card, by hand, by code and by Google alike, so it is matched each time and no Google id is kept. A
  company that gives a leaver's address to somebody else gives them these bookings too, as an emailed code would.
- *A stranger's number.* Google proves an address, never a number: ADR 0159 unchanged.
- *A leaked secret.* It lives in the server's settings only, and is changed at Google without a release. Our log lines
  carry ids, a status and Google's error word.
- *Many requests.* The button and the return share the ten a minute per network address of the sign-in.
- *Whoever holds the Google account opens the bookings*, as whoever reads the inbox already could.

## Switch and rollback

`Features:ClientGoogle`, off by default. It also needs `Google:ClientId`, `Google:ClientSecret`, `ClientPortal` and
`ClientPasswords` (whose pages carry the button and the fallback), and does nothing while `TextCodes` is on. Off, every
address is a 404. Rollback: switch it off. Clients without a password choose one with "Forgot password?" or use the
emailed link; their cards stay as they are.

## What the owner does at Google

At <https://console.cloud.google.com>, once for all salons (checked against Google's help pages on 2026-12-28):

1. Make a project, then open **Google Auth Platform**.
2. **Branding:** app name `Bookleo`, a support email, the home page and the privacy page, and `bookleo.co.uk` as an authorised
   domain. Google wants the domain verified as ours. Until Google has reviewed the brand, its page may not show the name
   "Bookleo"; a logo always needs that review. Neither the name nor the logo is needed for signing in to work.
3. **Audience:** External. Then **Publish app**: "Testing" is for trying it out.
4. **Data access:** `openid`, `.../auth/userinfo.email`, `.../auth/userinfo.profile` and nothing else. They are
   not among the sensitive scopes that Google reviews.
5. **Clients → Create client → Web application.** Authorised redirect URI, letter for letter:
   `https://app.bookleo.co.uk/signin/google`. No JavaScript origins. Copy the secret at once: Google
   shows it in full only this one time. A change here can take from five minutes to a few hours to work.
6. On the server: `Google__ClientId`, `Google__ClientSecret`, `Features__ClientGoogle=true`, and
   `Google__CallbackUrl=https://app.bookleo.co.uk/signin/google` when the first of `Tenancy:BaseDomains` is another domain.

To try it on a developer's machine, use a second client with the redirect address `http://localhost:5227/signin/google` (Google
takes plain `http` for `localhost` only) and put `Google:ClientId`, `Google:ClientSecret`, `Google:CallbackUrl` (that address)
and `Tenancy:PublicPort` (`5227`) in the user secrets.

## Consequences and limits

- **Content Security Policy.** The app sends none for its pages today, so nothing blocks a form that ends at Google. When one
  is added, the two pages with the button need `form-action 'self' https://accounts.google.com`, and only those two.
- The button posts the form it stands in. A password already typed there reaches our own server and is not read.
- Google refuses to show its page inside some apps' built-in browsers. The other ways in stay.
- Old `@googlemail.com` addresses get a code: Google's rule names `@gmail.com` only.
- A trip that stops at the last page counts as one of the three codes an hour of that address, though none was sent.
- The app for phones (ADR 0097) has no Google button.
