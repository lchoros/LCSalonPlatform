using Microsoft.AspNetCore.Mvc;
using Salon.Core.Cqrs;
using Salon.Services.Booking;
using Salon.Services.Payments;
using Salon.Web.Framework.Booking;
using Salon.Web.Framework.ClientPortal;
using Salon.Web.Framework.Controllers;
using Salon.Web.Framework.Mvc;

namespace Salon.Web.Features.Booking.AskMoneyBack;

/// <summary>The client behind a visit's link asks for the money of a late cancellation (ADR 0173). False when there was nothing to ask for.</summary>
public sealed record AskMoneyBackCommand(string Token, string? Reason) : ICommand<bool>
{
    /// <summary>The token is a credential and the reason is the client's; both stay out of log lines.</summary>
    public override string ToString() => nameof(AskMoneyBackCommand);
}

public sealed class AskMoneyBackHandler(IPublicBookingService publicBooking, IMoneyBackService moneyBack) : IRequestHandler<AskMoneyBackCommand, bool>
{
    public async Task<bool> HandleAsync(AskMoneyBackCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return await publicBooking.FindByTokenAsync(request.Token, cancellationToken) is { } visit
            && await moneyBack.AskAsync(visit.Id, request.Reason, cancellationToken);
    }
}

/// <summary>
/// <c>POST /book/cancel/{token}/money-back</c> (ADR 0173). Only the visit's own client gets this far, as on the page that
/// cancels (ADR 0154). Every answer is that page, which says how the money stands.
/// </summary>
[RequireTenant]
[Route("book/cancel/{token}/money-back")]
public sealed class AskMoneyBackController(IDispatcher dispatcher) : SalonControllerBase
{
    /// <summary>Somebody who had to sign in first comes back to the address they posted to.</summary>
    [HttpGet("")]
    public IActionResult Back(string token) => LocalRedirect(PublicBookingDefaults.CancelPath(token));

    [HttpPost("")]
    [ValidateAntiForgeryToken]
    [VisitOwnerOnly]
    public async Task<IActionResult> Ask(string token, string? reason, CancellationToken cancellationToken)
    {
        await dispatcher.SendAsync(new AskMoneyBackCommand(token, reason), cancellationToken);
        return LocalRedirect(PublicBookingDefaults.CancelPath(token));
    }
}