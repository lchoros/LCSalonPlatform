using NodaTime;
using NodaTime.Text;
using Salon.Core.Cqrs;
using Salon.Core.Tenancy;
using Salon.Services.Booking;
using Salon.Services.ClientPortal;
using Salon.Services.Localization;
using Salon.Services.Tenancy;
using Salon.Web.Framework.Booking;
using Salon.Web.Framework.Booking.Details;

namespace Salon.Web.Features.Booking.EnterDetails;

/// <summary>
/// Who is signed in on this device, for the last step to show instead of the form (ADR 0102); null when the sign-in
/// no longer stands. A query: no transaction, tenant required, and the card comes through the tenant filter.
/// </summary>
/// <param name="ClientId">The card the session hangs on, from the client's own cookie.</param>
/// <param name="SignedInAt">When the code was entered.</param>
public sealed record SignedInClientQuery(Guid ClientId, Instant SignedInAt) : IQuery<ClientPortalClient?>;

public sealed class SignedInClientHandler(IClientPortalService portal) : IRequestHandler<SignedInClientQuery, ClientPortalClient?>
{
    public Task<ClientPortalClient?> HandleAsync(SignedInClientQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return portal.FindClientAsync(request.ClientId, request.SignedInAt, cancellationToken);
    }
}

/// <summary>
/// The last step posted by a client who is signed in (ADR 0102): the chosen slot and nothing typed. The number was
/// proven when they signed in, so the booking is made at once, without a code. The answer is the appointment, or null
/// when the sign-in no longer stands.
/// </summary>
/// <param name="ClientId">From the client's own cookie, never from the form.</param>
/// <param name="SignedInAt">From the cookie likewise.</param>
/// <param name="Start">The slot as an ISO-8601 instant, as the time picker linked it.</param>
/// <param name="StaffMemberId">Null for "anyone available".</param>
/// <param name="MarketingConsent">The tick, shown only to a client whose card does not carry the consent yet.</param>
/// <param name="Also">The further services of a visit booked as several (ADR 0095).</param>
/// <param name="With">Who does each of those (ADR 0096).</param>
public sealed record BookSignedInCommand(
    Guid ClientId,
    Instant SignedInAt,
    Guid ServiceId,
    string? Start,
    Guid? StaffMemberId,
    bool MarketingConsent,
    string? Also = null,
    string? With = null) : ICommand<Guid?>;

/// <summary>Runs inside the pipeline's transaction (ADR 0003): the consent, the appointment and its outbox rows commit together.</summary>
public sealed class BookSignedInHandler(
    IPublicBookingService publicBooking,
    ITenantContext tenantContext,
    ITenantLookup tenantLookup,
    ILocalizationService localizer,
    IVisitBasket basket) : IRequestHandler<BookSignedInCommand, Guid?>
{
    public async Task<Guid?> HandleAsync(BookSignedInCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        // The controller has already sent anything that is not an ISO instant back to the time picker.
        var start = InstantPattern.ExtendedIso.Parse(request.Start?.Trim() ?? string.Empty);
        if (!start.Success)
        {
            throw new ArgumentException($"'{request.Start}' is not an ISO-8601 instant.", nameof(request));
        }

        string? wording = null;
        if (request.MarketingConsent)
        {
            var tenantId = tenantContext.TenantId ?? throw new TenantViolationException($"{nameof(BookSignedInCommand)} requires a tenant in scope.");
            var tenant = await tenantLookup.FindByIdAsync(tenantId, cancellationToken) ?? throw new InvalidOperationException($"Tenant {tenantId} is in scope but has no row.");
            wording = StartBookingHandler.ConsentWording(localizer, tenant.Name);
        }

        var extras = basket.Read(request.Also, request.ServiceId);
        return await publicBooking.BookForClientAsync(
            new PublicBookingForClientRequest(
                request.ClientId,
                request.SignedInAt,
                request.ServiceId,
                request.StaffMemberId,
                start.Value,
                request.MarketingConsent,
                wording,
                extras,
                [.. basket.ReadStaff(request.With, extras.Count).Select(a => Guid.TryParse(a, out var person) ? person : (Guid?)null)]),
            cancellationToken);
    }
}
