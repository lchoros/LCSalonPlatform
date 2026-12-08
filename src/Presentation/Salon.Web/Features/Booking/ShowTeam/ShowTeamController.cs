using Microsoft.AspNetCore.Mvc;
using Salon.Core.Cqrs;
using Salon.Web.Framework.Controllers;
using Salon.Web.Framework.Mvc;

namespace Salon.Web.Features.Booking.ShowTeam;

/// <summary>
/// <c>/team</c> on a salon's address (ADR 0109): the people a client can book, each with their face, name, role line, a
/// few words and a way to book with them. No sign-in. The bare platform domain has no such page.
/// </summary>
[RequireTenant]
[Route("team")]
public sealed class ShowTeamController(IDispatcher dispatcher) : SalonControllerBase
{
    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
        => View(await dispatcher.SendAsync(new ShowTeamQuery(), cancellationToken));
}