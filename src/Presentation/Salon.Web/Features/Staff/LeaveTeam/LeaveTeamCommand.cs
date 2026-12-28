using Microsoft.EntityFrameworkCore;
using Salon.Core.Cqrs;
using Salon.Data;
using Salon.Services.Staff;

namespace Salon.Web.Features.Staff.LeaveTeam;

/// <summary>What the person leaves behind (ADR 0162); null when the salon has no such person.</summary>
public sealed record LeaveTeamQuery(Guid StaffMemberId) : IQuery<LeavingPerson?>;

/// <summary>
/// Makes the person inactive and, when asked, switches their login off in the same transaction. A login that may not be
/// switched off stops the whole request, so nobody is left half gone. Visits are never touched. Null when the salon has
/// no such person.
/// </summary>
/// <param name="SwitchOffLogin">
/// The login the page showed, or null to leave it as it is. Named rather than a yes, so a link changed meanwhile cannot
/// switch off somebody else. Whether the signed-in person may do it is the controller's check.
/// </param>
public sealed record LeaveTeamCommand(Guid StaffMemberId, Guid? SwitchOffLogin) : ICommand<LoginSwitchOff?>;

public sealed class LeaveTeamQueryHandler(IStaffLeavingService leaving) : IRequestHandler<LeaveTeamQuery, LeavingPerson?>
{
    public Task<LeavingPerson?> HandleAsync(LeaveTeamQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return leaving.FindAsync(request.StaffMemberId, cancellationToken);
    }
}

public sealed class LeaveTeamHandler(SalonDbContext db, IStaffLeavingService leaving) : IRequestHandler<LeaveTeamCommand, LoginSwitchOff?>
{
    public async Task<LoginSwitchOff?> HandleAsync(LeaveTeamCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var person = await db.StaffMembers.FirstOrDefaultAsync(s => s.Id == request.StaffMemberId, cancellationToken);
        if (person is null)
        {
            return null;
        }

        if (request.SwitchOffLogin is { } login
            && await leaving.SwitchLoginOffAsync(person.Id, login, cancellationToken) is var outcome and not LoginSwitchOff.Allowed)
        {
            return outcome;
        }

        person.IsActive = false;
        await db.SaveChangesAsync(cancellationToken);
        return LoginSwitchOff.Allowed;
    }
}
