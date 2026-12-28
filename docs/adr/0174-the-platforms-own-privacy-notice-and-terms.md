# 0174. The platform's own privacy notice, terms and data processing terms

Status: Proposed - Tier 2 (privacy), the owner approves by merging
Date: 2026-12-28

Each salon has its privacy notice at `/privacy` on its own address (ADR 0063). The platform had none. Google asks for a public
privacy page before clients can sign in with Google (ADR 0163), and a salon that opens an account (ADR 0075, ADR 0169) should
see what it agrees to and how its clients' details are handled.

**The three texts are drafts. No lawyer has seen them. The owner should have them checked before any salon pays.**

## Decision

- **`/privacy`, `/terms` and `/data-processing` on the platform's own address**, readable by anybody, status 200, no redirect,
  open to search engines, with a canonical link to the `app.` address. English and Polish.
- **On a salon's address nothing changes.** `/privacy` is the salon's own notice. `/terms` and `/data-processing` are a 404: a
  salon has no such page, and ours are between us and the salon, not its clients.
- **The host decides which `/privacy` answers**, by an action constraint (`PlatformLegalPageAttribute`), because the salon in
  scope is not known yet when the route is chosen.
- **Who runs the platform comes from the server's settings**, section `Operator`: `Name`, `Email`, and `PostalAddress` if wanted.
  They are empty in the repository. Without a name and an email the pages are a 404 and nothing links to them.
- **Links** in the footer of the platform's pages, and one sentence at both steps of opening a salon: "By opening a salon you
  agree to the terms and the data processing terms". They open in a new tab, so a half-filled form is not lost.
- **No tick box.** A contract needs a clear notice before the button, not a tick, and consent is not the reason we use
  these details.
- **The new salon keeps which versions were in force** (`SignUpTermsSettings`, two dates in the salon's settings, written with
  the salon). No migration. It is the version at the moment the form is sent.
- **A statement about the product must be true of the code.** Whoever changes what is kept, sent or set as a cookie changes
  `Legal.*` too and moves the date in `LegalPageDefaults`.
- **Kinds of helpers, not companies.** Which company sends a text is a server setting. No place of storage, certificate,
  uptime or backup period is claimed, because the code proves none.

## Google

Google's Limited Use rules are for its sensitive and restricted scopes (policy read on 2026-12-28). We ask only for `openid`,
`email` and `profile`, so the page says "where they apply" and states in plain words what we do and do not do.

## Before the owner fills in the settings

The texts promise things that no code does. The owner must be ready to keep them, or change the text:

- closing a salon's account and deleting its data by hand when asked: there is no button for it;
- answering people within a month, and telling a salon without delay when details are lost;
- keeping a list of the companies that help, with where they work, and emailing owners before it changes;
- a data processing contract with each of those companies;
- emailing owners before the terms change.

And two things about the server: texts must go through a real provider, because `Sms.Log` writes each text and number to the
log and to one inbox; and the settings must keep `PublicBooking:VerificationRetention` at about a day.

## For the person who checks the texts

- Not written: a limit on liability, which country's law applies, payment terms, a notice period. They need the owner's
  decision and a lawyer.
- The cookie that fills in the booking form next time (`salon.returning`) lasts a year and is set without asking. The page
  says so. Whether it may be set without asking is a question for them.
- The page names a contract and legitimate interest as the reasons for using owners' and teams' details.

## Rollback

Empty `Operator:Name`: the pages and links are gone at once. Reverting the merge leaves two settings rows per new salon, which
nothing reads.
