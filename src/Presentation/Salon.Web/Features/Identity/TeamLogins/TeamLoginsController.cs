using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using NodaTime;
using Salon.Core.Cqrs;
using Salon.Core.Identity;
using Salon.Core.Tenancy;
using Salon.Services.Identity;
using Salon.Services.Staff;
using Salon.Services.Tenancy;
using Salon.Web.Framework.Controllers;
using Salon.Web.Framework.Mvc;

namespace Salon.Web.Features.Identity.TeamLogins;

/// <summary>The salon's logins, owners first (ADR 0076). A query: it reads, never writes.</summary>
public sealed record TeamLoginsQuery : IQuery<TeamLoginList>;

/// <param name="ActiveOwners">How many active owner logins the salon has; at one, that owner cannot be turned off or demoted.</param>
public sealed record TeamLoginList(IReadOnlyList<TeamLogin> Logins, int ActiveOwners);

/// <param name="LastSignIn">In the salon's zone; null for a login never used.</param>
/// <param name="Person">The name of the person this login belongs to (ADR 0125); null for nobody.</param>
/// <param name="Invitation">The emailed link nobody has used yet (ADR 0148); null for a login that was used or is off.</param>
public sealed record TeamLogin(Guid Id, string DisplayName, string Email, Role Role, bool IsActive, LocalDateTime? LastSignIn, string? Person = null, TeamInvitation? Invitation = null)
{
    /// <summary>On and never used: the owner may email a link to choose a password (ADR 0148).</summary>
    public bool CanBeInvited => IsActive && LastSignIn is null;

    /// <summary>The resource key of that button.</summary>
    public string InviteLabel => Invitation is null ? "Identity.Team.Invite" : "Identity.Team.InviteAgain";
}

/// <param name="Until">When its link stops working, in the salon's zone.</param>
public sealed record TeamInvitation(LocalDateTime Until, bool Expired);

public sealed class TeamLoginsHandler(
    IUserService users,
    IStaffLoginService people,
    IStaffInvitationService invitations,
    IClock clock,
    ITenantContext tenantContext,
    ITenantLookup tenantLookup) : IRequestHandler<TeamLoginsQuery, TeamLoginList>
{
    public async Task<TeamLoginList> HandleAsync(TeamLoginsQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        // The tenant guard has already refused tenant-less requests; this only narrows the type.
        var tenantId = tenantContext.TenantId ?? throw new TenantViolationException($"{nameof(TeamLoginsQuery)} requires a tenant in scope.");
        var tenant = await tenantLookup.FindByIdAsync(tenantId, cancellationToken)
            ?? throw new InvalidOperationException($"Tenant {tenantId} is in scope but has no row.");
        var zone = DateTimeZoneProviders.Tzdb.GetZoneOrNull(tenant.TimeZoneId) ?? DateTimeZone.Utc;
        var logins = await users.ListAsync(cancellationToken);
        var persons = await people.PeopleByLoginAsync(cancellationToken);
        var open = await invitations.OpenAsync(cancellationToken);
        var now = clock.GetCurrentInstant();
        return new TeamLoginList(
            [.. logins.Select(u => new TeamLogin(u.Id, u.DisplayName, u.Email, u.Role, u.IsActive, u.LastLoginAt?.InZone(zone).LocalDateTime, persons.GetValueOrDefault(u.Id), InvitationOf(u)))],
            logins.Count(u => u.IsActive && u.Role == Role.Owner));

        TeamInvitation? InvitationOf(User user)
            => StaffLoginLinkRules.CanBeInvited(user) && open.TryGetValue(user.Id, out var until)
                ? new TeamInvitation(until.InZone(zone).LocalDateTime, until <= now)
                : null;
    }
}

/// <param name="Flash">Confirmation left by a change (post-redirect-get), if any.</param>
/// <param name="Problem">Why an invitation was not sent (ADR 0148), if so.</param>
public sealed record TeamLoginsViewModel(TeamLoginList List, Guid? CurrentUserId, string? Flash, string? Problem);

/// <summary>
/// <c>/admin/settings/team</c>, owner only (ADR 0076): every login of the salon — who, their email, their role,
/// whether it is on and when it was last used — with the way to add one or change one. The salon's people without
/// a login live on the Staff pages; this page is only about who can sign in.
/// </summary>
[RequireTenant]
[RequirePermission(Permissions.SettingsManage)]
[Route("admin/settings/team")]
public sealed class TeamLoginsController(IDispatcher dispatcher) : SalonControllerBase
{
    public const string ListPath = "/admin/settings/team";

    public static string EditPath(Guid userId) => $"{ListPath}/{userId}";

    public static string InvitePath(Guid userId) => $"{ListPath}/{userId}/invite";

    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
        => View(new TeamLoginsViewModel(await dispatcher.SendAsync(new TeamLoginsQuery(), cancellationToken), CurrentUserId(), TakeFlash(), TakeProblem()));

    private Guid? CurrentUserId() => Guid.TryParse(User.FindFirstValue(UserClaimTypes.Subject), out var id) ? id : null;
}