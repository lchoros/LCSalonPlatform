using System.Net.Mime;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Salon.Api.Contracts.Booking;
using Salon.Core.Booking;
using Salon.Core.Cqrs;
using Salon.Web.Framework.Api;
using Salon.Web.Framework.Booking;
using Salon.Web.Framework.Booking.Code;

namespace Salon.Web.Features.Api.Booking.SendCodeAgain;

/// <summary>
/// <c>POST /api/v1/booking/verify/{verificationId}/again</c> (ADR 0172): "Send again" of the code page, as JSON. The rule
/// is the pages' own (ADR 0166), and a press counts as a request for a code against the address it comes from.
/// </summary>
[Route(BookingApi.Root)]
public sealed class SendAgainApiController(IDispatcher dispatcher) : BookingApiControllerBase
{
    [HttpPost("verify/{verificationId:guid}/again")]
    [Consumes(MediaTypeNames.Application.Json)]
    [EnableRateLimiting(PublicBookingDefaults.SmsCodeRateLimitPolicy)]
    public async Task<ActionResult<SendAgainResponse>> Again(Guid verificationId, [FromBody] SendAgainRequest? request, CancellationToken cancellationToken)
    {
        if (request is null || !ModelState.IsValid)
        {
            return Unreadable(ModelState);
        }

        if (await dispatcher.SendAsync(new PendingVerificationQuery(verificationId), cancellationToken) is null)
        {
            return Missing();
        }

        var outcome = await dispatcher.SendAsync(new SendCodeAgainCommand(verificationId, PhoneVerificationPurpose.Booking), cancellationToken);

        // Read after the press: the wait and the life are those of the newest code.
        var again = await dispatcher.SendAsync(new CodeAgainQuery(verificationId), cancellationToken);
        var pending = await dispatcher.SendAsync(new PendingVerificationQuery(verificationId), cancellationToken);
        return Ok(SendAgainResponseMapper.ToResponse(outcome, again, pending?.AppointmentId));
    }
}