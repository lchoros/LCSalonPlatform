using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using NodaTime;
using Salon.Core.Cqrs;
using Salon.Core.Domain;
using Salon.Core.Payments;
using Salon.Core.Settings;
using Salon.Core.Tenancy;
using Salon.Services.Booking;
using Salon.Services.Localization;
using Salon.Services.Payments;
using Salon.Services.Settings;
using Salon.Services.Tenancy;
using Salon.Web.Framework.Booking;
using Salon.Web.Framework.ClientPortal;
using Salon.Web.Framework.Controllers;
using Salon.Web.Framework.Mvc;

namespace Salon.Web.Features.Booking.CancelBooking;

/// <summary>
/// <c>/book/cancel/{token}</c> (ADR 0014). GET shows the appointment and a confirm button; POST cancels it as the client.
/// A token this salon does not know, one already used, or an appointment that has started gets a localized message on
/// the same page (200, not 404: the client followed a link from their own SMS and deserves an explanation).
/// Only the visit's own client gets this far (ADR 0154): <see cref="VisitOwnerOnlyAttribute"/> asks anybody else for a code.
/// </summary>
[RequireTenant]
[Route("book/cancel")]
public sealed class CancelBookingController(IDispatcher dispatcher, ITenantContext tenantContext, ITenantLookup tenantLookup, ISettingService settings, IMoneyBackService moneyBack, ILocalizationService localizer, IClock clock) : SalonControllerBase
{
    [HttpGet("{token}")]
    [VisitOwnerOnly]
    public async Task<IActionResult> Cancel(string token, CancellationToken cancellationToken)
    {
        var appointment = await dispatcher.SendAsync(new CancelBookingQuery(token), cancellationToken);
        var state = appointment switch
        {
            null => CancelState.Invalid,
            { IsActive: false } => CancelState.Already,
            _ when appointment.Start <= clock.GetCurrentInstant() => CancelState.TooLate,
            _ => CancelState.Confirm,
        };
        return View(await ViewModelAsync(appointment, state, cancellationToken));
    }

    /// <summary>
    /// <c>/v/{token}</c> (ADR 0031): the short address messages carry. It only forwards to the page above, which also
    /// explains a link that is unknown or used; the token is escaped, so the target is always a path on this site.
    /// </summary>
    [HttpGet(PublicBookingDefaults.ShortLinkPrefix + "/{token}")]
    public IActionResult ShortLink(string token) => LocalRedirect(PublicBookingDefaults.CancelPath(token));

    [HttpPost("{token}")]
    [ValidateAntiForgeryToken]
    [VisitOwnerOnly]
    public async Task<IActionResult> CancelConfirmed(string token, bool askMoneyBack, string? reason, CancellationToken cancellationToken)
    {
        var result = await dispatcher.SendAsync(new CancelBookingCommand(token, askMoneyBack, reason), cancellationToken);
        var state = result.Outcome switch
        {
            PublicCancellationOutcome.Cancelled => CancelState.Cancelled,
            PublicCancellationOutcome.AlreadyCancelled => CancelState.Already,
            PublicCancellationOutcome.TooLate => CancelState.TooLate,
            _ => CancelState.Invalid,
        };
        return View("Cancel", await ViewModelAsync(result.Appointment, state, cancellationToken));
    }

    private async Task<CancelBookingViewModel> ViewModelAsync(PublicAppointment? appointment, CancelState state, CancellationToken cancellationToken)
    {
        // [RequireTenant] has already turned a tenant-less request into a 404; instants are shown in the salon's zone (rule 5).
        var tenant = await tenantLookup.FindByIdAsync(tenantContext.TenantId!.Value, cancellationToken);
        var zone = (tenant is null ? null : DateTimeZoneProviders.Tzdb.GetZoneOrNull(tenant.TimeZoneId)) ?? DateTimeZone.Utc;
        // Inside the notice period of the salon's policy (ADR 0022) a change is no longer offered and a cancellation may
        // carry a fee: the client is told before they confirm, and again once it is done.
        var insideNotice = false;
        Money? lateFee = null;
        if (appointment is not null && state is CancelState.Confirm or CancelState.Cancelled)
        {
            var policy = await settings.LoadAsync<CancellationPolicySettings>(cancellationToken);
            insideNotice = CancellationPolicy.IsInsideNotice(appointment.Start, clock.GetCurrentInstant(), policy.FreeChangeHours);
            var amount = insideNotice ? CancellationPolicy.FeeAmount(appointment.Price.Amount, policy.LateCancellationFeePercent) : 0m;
            lateFee = amount > 0m ? appointment.Price with { Amount = amount } : null;
        }

        var money = appointment is null ? null : await moneyBack.GetForVisitAsync(appointment.Id, cancellationToken);
        var culture = CultureInfo.CurrentCulture;
        return new CancelBookingViewModel(appointment, state, tenant?.Name ?? string.Empty, zone, insideNotice, lateFee)
        {
            MoneyBefore = money is null || state != CancelState.Confirm ? null : MoneyBackText.BeforeCancelling(localizer, money, insideNotice, culture),
            Money = money is null || state == CancelState.Confirm
                ? []
                : [.. money.Cancelled.Select(c => new CancelledMoney(money.Cancelled.Count > 1 ? c.ServiceName : null, MoneyBackText.Lines(localizer, c, zone, culture)))],
            CanAsk = money is { CanAsk: true },
        };
    }
}

public enum CancelState
{
    Confirm,
    Cancelled,
    Already,
    TooLate,
    Invalid,
}

/// <param name="InsideNotice">True when the free-change period of the salon's policy is over (ADR 0022).</param>
/// <param name="LateFee">The late-cancellation fee the salon may charge; null when the policy sets none or the cancellation is in time.</param>
public sealed record CancelBookingViewModel(PublicAppointment? Appointment, CancelState State, string SalonName, DateTimeZone Zone, bool InsideNotice = false, Money? LateFee = null)
{
    /// <summary>What happens to the money they paid if they cancel now (ADR 0173); null when they paid none.</summary>
    public string? MoneyBefore { get; init; }

    /// <summary>What became of the money of the cancelled visit, for each service it was paid for.</summary>
    public IReadOnlyList<CancelledMoney> Money { get; init; } = [];

    /// <summary>The visit was cancelled late and the client has not asked for the money yet.</summary>
    public bool CanAsk { get; init; }

    public bool OffersToAsk => State == CancelState.Confirm && InsideNotice && MoneyBefore is not null;

    public bool ShowsVisit => Appointment is not null && (State is CancelState.Confirm or CancelState.Cancelled || Money.Count > 0);

    public string AskPath => PublicBookingDefaults.MoneyBackPath(Appointment?.PublicToken ?? string.Empty);
}

/// <param name="ServiceName">Set only when more than one service of the visit was paid for.</param>
public sealed record CancelledMoney(string? ServiceName, IReadOnlyList<string> Lines);