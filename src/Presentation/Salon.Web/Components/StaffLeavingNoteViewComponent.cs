using Microsoft.AspNetCore.Mvc;
using Salon.Services.Staff;

namespace Salon.Web.Components;

/// <summary>
/// "No longer works here, but 3 visits are still booked with Anna" on the person's page (ADR 0162), until no visit is
/// left and their login is off, so it is not forgotten. Renders nothing for somebody who works here. A view component,
/// not a slice: the page belongs to the EditStaff slice and the page it leads to to the LeaveTeam slice.
/// </summary>
public sealed class StaffLeavingNoteViewComponent(IStaffLeavingService leaving) : ViewComponent
{
    public async Task<IViewComponentResult> InvokeAsync(Guid staffMemberId)
        => await leaving.FindAsync(staffMemberId, HttpContext.RequestAborted) is { IsActive: false } person && (person.VisitCount > 0 || person.LoginIsOn)
            ? View(new StaffLeavingNoteModel(person, $"/admin/staff/{staffMemberId}/leaving"))
            : Content(string.Empty);
}

/// <param name="LeavingPath">Where the visits and the login are dealt with; the LeaveTeam slice owns the route.</param>
public sealed record StaffLeavingNoteModel(LeavingPerson Person, string LeavingPath);
