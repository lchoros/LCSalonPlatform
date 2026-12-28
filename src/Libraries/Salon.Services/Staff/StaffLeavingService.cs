using Microsoft.EntityFrameworkCore;
using NodaTime;
using Salon.Core.Appointments;
using Salon.Core.Identity;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Services.Availability;
using Salon.Services.Identity;
using Salon.Services.Tenancy;

namespace Salon.Services.Staff;

/// <summary>Reads through the tenant filter (ADR 0162). Of a client only the name is selected; of a login never the email.</summary>
internal sealed class StaffLeavingService(
    SalonDbContext db,
    IUserService users,
    IStaffLoginService people,
    ITenantContext tenantContext,
    ITenantLookup tenantLookup,
    IClock clock) : IStaffLeavingService
{
    public async Task<LeavingPerson?> FindAsync(Guid staffMemberId, CancellationToken cancellationToken = default)
    {
        var person = await db.StaffMembers.AsNoTracking()
            .Where(s => s.Id == staffMemberId)
            .Select(s => new { s.DisplayName, s.IsActive, s.UserId })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (person is null)
        {
            return null;
        }

        var zone = await TenantZone.ResolveAsync(tenantContext, tenantLookup, cancellationToken).ConfigureAwait(false);
        var now = clock.GetCurrentInstant();
        var today = now.InZone(zone).Date;

        // Still to come, as the dashboard counts it: it holds its time and has not ended.
        var active = AppointmentStateMachine.Active.ToArray();
        var visits = db.Appointments.AsNoTracking()
            .Where(a => a.StaffMemberId == staffMemberId && a.End > now && active.Contains(a.Status));
        var count = await visits.CountAsync(cancellationToken).ConfigureAwait(false);
        var shown = await visits
            .OrderBy(a => a.Start).ThenBy(a => a.Id)
            .Take(LeavingPerson.VisitsShown)
            .Select(a => new
            {
                a.Id,
                a.Start,
                Client = db.Clients.Where(c => c.Id == a.ClientId).Select(c => c.FirstName + " " + c.LastName).FirstOrDefault(),
                Service = db.Services.Where(s => s.Id == a.ServiceId).Select(s => s.Name).FirstOrDefault(),
            })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var waiting = await db.WaitlistEntries
            .CountAsync(w => w.StaffMemberId == staffMemberId && w.ClosedAt == null && (w.NotAfter == null || w.NotAfter >= today), cancellationToken).ConfigureAwait(false);

        return new LeavingPerson(
            staffMemberId,
            person.DisplayName,
            person.IsActive,
            person.UserId is { } loginId ? await LoginAsync(loginId, cancellationToken).ConfigureAwait(false) : null,
            count,
            [.. shown.Select(v => new LeavingVisit(v.Id, v.Start.InZone(zone).LocalDateTime, (v.Client ?? string.Empty).Trim(), v.Service ?? string.Empty))],
            waiting);
    }

    public async Task<LoginSwitchOff> CheckLoginAsync(Guid staffMemberId, Guid loginId, CancellationToken cancellationToken = default)
    {
        var logins = await users.ListAsync(cancellationToken).ConfigureAwait(false);
        var login = logins.FirstOrDefault(u => u.Id == loginId);
        if (login is { IsActive: false })
        {
            // A second tap, or the owner did it on the team page meanwhile: what was asked for is already so.
            return LoginSwitchOff.Allowed;
        }

        if (login is null || !await db.StaffMembers.AnyAsync(s => s.Id == staffMemberId && s.UserId == loginId, cancellationToken).ConfigureAwait(false))
        {
            return LoginSwitchOff.NotTheirs;
        }

        return OwnerLoginRules.IsLastActiveOwner(logins, loginId) ? LoginSwitchOff.LastOwner : LoginSwitchOff.Allowed;
    }

    public async Task<LoginSwitchOff> SwitchLoginOffAsync(Guid staffMemberId, Guid loginId, CancellationToken cancellationToken = default)
    {
        var check = await CheckLoginAsync(staffMemberId, loginId, cancellationToken).ConfigureAwait(false);
        if (check == LoginSwitchOff.Allowed && await users.FindByIdAsync(loginId, cancellationToken).ConfigureAwait(false) is { IsActive: true })
        {
            await users.DeactivateAsync(loginId, cancellationToken).ConfigureAwait(false);
            await people.LinkAsync(loginId, null, cancellationToken).ConfigureAwait(false);
        }

        return check;
    }

    private async Task<LeavingLogin?> LoginAsync(Guid loginId, CancellationToken cancellationToken)
    {
        var logins = await users.ListAsync(cancellationToken).ConfigureAwait(false);
        return logins.FirstOrDefault(u => u.Id == loginId) is { } login
            ? new LeavingLogin(
                login.Id,
                login.DisplayName,
                login.Role,
                login.IsActive,
                OwnerLoginRules.IsLastActiveOwner(logins, loginId),
                [.. logins.Where(u => u.IsActive && RolePermissions.For(u.Role).Contains(Permissions.SettingsManage)).Select(u => u.DisplayName)])
            : null;
    }
}
