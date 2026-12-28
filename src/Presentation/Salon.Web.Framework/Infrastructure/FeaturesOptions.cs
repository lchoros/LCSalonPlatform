namespace Salon.Web.Framework.Infrastructure;

/// <summary>
/// Host-level feature flags (section "Features"). New slices ship behind a flag that defaults to off (CLAUDE.md Tier 1);
/// <c>appsettings.Development.json</c> turns them on locally. Gate a controller or action with
/// <c>[FeatureGate(nameof(FeaturesOptions.Preview))]</c>. Admin screens are guarded by <c>[RequirePermission]</c> (ADR 0009),
/// not by a flag.
/// </summary>
public sealed class FeaturesOptions
{
    public const string SectionName = "Features";

    /// <summary>Screens that are built but not yet released. Nothing uses it today; it keeps the gate exercised.</summary>
    public bool Preview { get; set; }

    /// <summary>Client CSV import from Booksy/Versum at /admin/clients/import (ADR 0019).</summary>
    public bool ClientImport { get; set; }

    /// <summary>The public sign-up page at /signup on the base domain (ADR 0075): off until the owner opens the door.</summary>
    public bool SignUp { get; set; }

    /// <summary>
    /// Stripe in test mode for the deposit of an online booking (ADR 0082, Tier 2): the pay step after the code, its
    /// return address and the webhook. Off everywhere unless the owner turns it on; the Stripe plugin reads the same key.
    /// </summary>
    public bool StripeDeposits { get; set; }

    /// <summary>A client's own pages at /my-bookings on a salon's host (ADR 0083): sign-in by text message code, upcoming visits. Off until the owner says.</summary>
    public bool ClientPortal { get; set; }

    /// <summary>
    /// The text-code sign-in of "My bookings" (ADR 0083). Off (ADR 0140): a text costs money each time a client signs
    /// in, so clients sign in by the emailed link (ADR 0113). The code of this sign-in stays for when it pays.
    /// </summary>
    public bool TextSignIn { get; set; }

    /// <summary>
    /// Every booking and waitlist code by text message (ADR 0014). Off (ADR 0149): a text costs the salon money on every
    /// request, so a code goes by email, and by text only when the number typed is already on somebody else's card.
    /// </summary>
    public bool TextCodes { get; set; }

    /// <summary>
    /// "Get started" (ADR 0153, Tier 2): a booking asks for the email address first and proves it, then signs the known
    /// client in or asks a new one for name and number. Needs <see cref="ClientPortal"/>, and does nothing while
    /// <see cref="TextCodes"/> is on. Off until the owner says.
    /// </summary>
    public bool GetStarted { get; set; }

    /// <summary>
    /// Clients sign in with an email address and a password (ADR 0159, Tier 2), chosen after a code to that address. Needs
    /// <see cref="ClientPortal"/>, and does nothing while <see cref="TextCodes"/> is on. Off until the owner says.
    /// </summary>
    public bool ClientPasswords { get; set; }

    /// <summary>
    /// "Continue with Google" on the client's sign-in pages (ADR 0163, Tier 2). Needs <see cref="ClientPasswords"/>, whose
    /// pages carry the button, and the section "Google" with a client id and secret. Off until the owner says.
    /// </summary>
    public bool ClientGoogle { get; set; }

    /// <summary>
    /// Several services in one online booking (ADR 0095): "Add another service" on the time page, the services one
    /// after another with one person. Off unless switched on; also closed while a payment gateway takes deposits online.
    /// </summary>
    public bool SeveralServices { get; set; }
}