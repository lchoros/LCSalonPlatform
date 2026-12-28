using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using NodaTime;
using Salon.Core.Cqrs;
using Salon.Core.Payments;
using Salon.Core.Tenancy;
using Salon.Services.ClientPortal;
using Salon.Services.Formatting;
using Salon.Services.Localization;
using Salon.Services.Payments;
using Salon.Services.Tenancy;
using Salon.Web.Framework.Booking;
using Salon.Web.Framework.ClientPortal;
using Salon.Web.Framework.Controllers;

namespace Salon.Web.Features.ClientPortal.ListVisits;

/// <summary>
/// <c>/my-bookings</c> (ADR 0083): the visits still ahead of the client who proved their number, each with the links
/// to the change and cancel pages that already exist (ADR 0014, ADR 0021), then the visits of the last year with how
/// each ended and "Book again" (ADR 0113). Only the client's own cookie opens it; a staff login does not. Without a
/// session that stands, the visitor is sent to the sign-in page: the password (ADR 0159) or the emailed link. The page is never cached.
/// </summary>
[ClientPortalGate]
public sealed class ListVisitsController(
    IDispatcher dispatcher,
    ITenantContext tenantContext,
    ITenantLookup tenantLookup,
    IClientPortalSession session,
    IClientSignIn signIn,
    ILocalizationService localizer) : SalonControllerBase
{
    [HttpGet(ClientPortalDefaults.VisitsPath)]
    public async Task<IActionResult> Visits(CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";

        // The gate has already turned a request without a salon into a 404.
        var tenantId = tenantContext.TenantId!.Value;
        var current = session.Read(Request, tenantId);
        var visits = current is null
            ? null
            : await dispatcher.SendAsync(new UpcomingVisitsQuery(current.ClientId, current.IssuedAt), cancellationToken);
        if (current is null || visits is null)
        {
            // Expired, another salon's, forged, or the card behind it has changed: the cookie goes and the client starts again.
            if (Request.Cookies.ContainsKey(ClientPortalDefaults.CookieName))
            {
                session.Clear(Response);
            }

            return Redirect(signIn.PagePath);
        }

        session.Slide(Response, current);
        var past = await dispatcher.SendAsync(new PastVisitsQuery(current.ClientId, current.IssuedAt), cancellationToken) ?? [];
        var money = await dispatcher.SendAsync(new CancelledVisitMoneyQuery(current.ClientId, current.IssuedAt), cancellationToken) ?? [];

        var tenant = await tenantLookup.FindByIdAsync(tenantId, cancellationToken);
        var zone = (tenant is null ? null : DateTimeZoneProviders.Tzdb.GetZoneOrNull(tenant.TimeZoneId)) ?? DateTimeZone.Utc;
        var culture = CultureInfo.CurrentCulture;
        return View(new ListVisitsViewModel(
            tenant?.Name ?? string.Empty,
            [.. visits.Select(v => RowFor(v, zone, culture))],
            [.. past.Select(v => PastRowFor(v, zone, culture))],
            PublicBookingDefaults.BookPath,
            ClientPortalDefaults.SignOutPath)
        {
            Flash = TakeFlash(),
            Money = [.. money.Select(m => MoneyRowFor(m, zone, culture))],
            PasswordPath = signIn.ByPassword ? ClientPortalDefaults.ForgotPasswordPath : null,
        });
    }

    private static VisitRow RowFor(ClientPortalVisit visit, DateTimeZone zone, CultureInfo culture)
    {
        var local = visit.Start.InZone(zone).LocalDateTime;
        return new VisitRow(
            visit.ServiceName,
            visit.StaffName,
            local.Date.ToDayHeading(culture),
            local.TimeOfDay.ToClockTime(),
            visit.Start.ToIso(),
            visit.PublicToken is { } change ? PublicBookingDefaults.ChangePath(change) : null,
            visit.PublicToken is { } cancel ? PublicBookingDefaults.CancelPath(cancel) : null);
    }

    /// <summary>The resource key of a past visit's state; null for one the salon has not recorded.</summary>
    public static string? StateKey(ClientPortalVisitState state) => state switch
    {
        ClientPortalVisitState.Done => "ClientPortal.Visits.State.Done",
        ClientPortalVisitState.Cancelled => "ClientPortal.Visits.State.Cancelled",
        ClientPortalVisitState.Missed => "ClientPortal.Visits.State.Missed",
        _ => null,
    };

    private static PastVisitRow PastRowFor(ClientPortalPastVisit visit, DateTimeZone zone, CultureInfo culture)
    {
        var local = visit.Start.InZone(zone).LocalDateTime;
        return new PastVisitRow(
            visit.ServiceName,
            visit.StaffName,
            local.Date.ToDayHeading(culture),
            local.TimeOfDay.ToClockTime(),
            visit.Start.ToIso(),
            StateKey(visit.State),
            visit.ServiceId is { } serviceId ? BookAgainPath(serviceId) : null);
    }

    private MoneyRow MoneyRowFor(CancelledVisitMoney visit, DateTimeZone zone, CultureInfo culture)
    {
        var local = visit.Start.InZone(zone).LocalDateTime;
        return new MoneyRow(
            visit.ServiceName,
            local.Date.ToDayHeading(culture),
            local.TimeOfDay.ToClockTime(),
            visit.Start.ToIso(),
            MoneyBackText.Lines(localizer, visit, zone, culture),
            visit is { State: MoneyBackState.SalonDecides, PublicToken: { } token } ? PublicBookingDefaults.CancelPath(token) : null);
    }

    /// <summary>The booking flow from its second step, as the service list links it (ChooseStaff: <c>/book/{serviceId}/staff</c>).</summary>
    private static string BookAgainPath(Guid serviceId) => $"{PublicBookingDefaults.BookPath}/{serviceId}/staff";
}

/// <param name="Day">The day in the salon's zone and the reader's language, e.g. "Tuesday 24 November 2026".</param>
/// <param name="Time">The time in the salon's zone, e.g. "10:30".</param>
/// <param name="StartIso">The instant, for the <c>time</c> element.</param>
/// <param name="ChangePath">The client's own change page; null for a visit that has no link (booked at the desk long ago).</param>
/// <param name="CancelPath">The client's own cancel page; null likewise.</param>
public sealed record VisitRow(string ServiceName, string StaffName, string Day, string Time, string StartIso, string? ChangePath, string? CancelPath);

/// <summary>A visit that has begun (ADR 0113), as its client sees it: no price, no note.</summary>
/// <param name="StateKey">The resource key of how it ended; null when the salon has not recorded it.</param>
/// <param name="BookAgainPath">The booking flow from this service; null when the salon no longer offers it.</param>
public sealed record PastVisitRow(string ServiceName, string StaffName, string Day, string Time, string StartIso, string? StateKey, string? BookAgainPath);

/// <summary>A cancelled visit that money was paid for (ADR 0173).</summary>
/// <param name="Lines">How the money stands, a sentence each.</param>
/// <param name="AskPath">Where the client asks for it; null when there is nothing to ask for.</param>
public sealed record MoneyRow(string ServiceName, string Day, string Time, string StartIso, IReadOnlyList<string> Lines, string? AskPath);

public sealed record ListVisitsViewModel(string SalonName, IReadOnlyList<VisitRow> Visits, IReadOnlyList<PastVisitRow> PastVisits, string BookPath, string SignOutPath)
{
    /// <summary>"Your password is saved"; null otherwise.</summary>
    public string? Flash { get; init; }

    public IReadOnlyList<MoneyRow> Money { get; init; } = [];

    /// <summary>Where the client chooses a password, or another one (ADR 0159); null while passwords are off.</summary>
    public string? PasswordPath { get; init; }
}