using Microsoft.EntityFrameworkCore;
using Salon.Data;

namespace Salon.Services.Staff;

/// <summary>
/// Reads and writes <c>staff_members.user_id</c> through the tenant filter (ADR 0125). The database holds one person per
/// login with a unique filtered index; this class refuses the cases a person can fix on the form before the index
/// would have to: a person who already belongs to another login, another salon's id, somebody turned off.
/// </summary>
internal sealed class StaffLoginService(SalonDbContext db) : IStaffLoginService
{
    public async Task<LinkedPerson?> FindForLoginAsync(Guid userId, CancellationToken cancellationToken = default)
        => await db.StaffMembers.AsNoTracking()
            .Where(s => s.UserId == userId && s.IsActive)
            .Select(s => new LinkedPerson(s.Id, s.DisplayName))
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<PersonChoice>> ChoicesAsync(CancellationToken cancellationToken = default)
    {
        var people = await db.StaffMembers.AsNoTracking()
            .Where(s => s.IsActive)
            .OrderBy(s => s.SortOrder).ThenBy(s => s.DisplayName).ThenBy(s => s.Id)
            .Select(s => new { s.Id, s.DisplayName, s.UserId })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var logins = await LoginNamesAsync(people.Where(p => p.UserId is not null).Select(p => p.UserId!.Value), cancellationToken).ConfigureAwait(false);
        return people
            .Select(p => p.UserId is { } id && logins.TryGetValue(id, out var name)
                ? new PersonChoice(p.Id, p.DisplayName, id, name)
                : new PersonChoice(p.Id, p.DisplayName, null, null))
            .ToArray();
    }

    public async Task<IReadOnlyDictionary<Guid, string>> PeopleByLoginAsync(CancellationToken cancellationToken = default)
        => await db.StaffMembers.AsNoTracking()
            .Where(s => s.IsActive && s.UserId != null)
            .ToDictionaryAsync(s => s.UserId!.Value, s => s.DisplayName, cancellationToken).ConfigureAwait(false);

    public async Task<StaffLinkCheck> CheckAsync(Guid? userId, Guid? staffMemberId, CancellationToken cancellationToken = default)
    {
        if (userId is { } id && !await db.Users.AsNoTracking().AnyAsync(u => u.Id == id, cancellationToken).ConfigureAwait(false))
        {
            return new StaffLinkCheck(StaffLinkOutcome.LoginNotFound);
        }

        if (staffMemberId is not { } personId)
        {
            return new StaffLinkCheck(StaffLinkOutcome.Allowed);
        }

        var person = await db.StaffMembers.AsNoTracking()
            .Where(s => s.Id == personId && s.IsActive)
            .Select(s => new { s.DisplayName, s.UserId })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (person is null)
        {
            return new StaffLinkCheck(StaffLinkOutcome.PersonNotFound);
        }

        // Somebody else's login holds the person. A login that no longer exists in this salon holds nobody.
        if (person.UserId is { } holder && holder != userId
            && (await LoginNamesAsync([holder], cancellationToken).ConfigureAwait(false)).TryGetValue(holder, out var holderName))
        {
            return new StaffLinkCheck(StaffLinkOutcome.PersonTaken, person.DisplayName, holderName);
        }

        return new StaffLinkCheck(StaffLinkOutcome.Allowed, person.DisplayName);
    }

    public async Task<StaffLinkCheck> LinkAsync(Guid userId, Guid? staffMemberId, CancellationToken cancellationToken = default)
    {
        var check = await CheckAsync(userId, staffMemberId, cancellationToken).ConfigureAwait(false);
        if (!check.IsAllowed)
        {
            return check;
        }

        // First let go of whoever the login belonged to, then hold the new person: two statements, so the unique index
        // never sees the login on two rows in between.
        await db.StaffMembers
            .Where(s => s.UserId == userId && s.Id != staffMemberId)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.UserId, (Guid?)null), cancellationToken).ConfigureAwait(false);
        if (staffMemberId is { } personId)
        {
            await db.StaffMembers
                .Where(s => s.Id == personId)
                .ExecuteUpdateAsync(s => s.SetProperty(m => m.UserId, userId), cancellationToken).ConfigureAwait(false);
        }

        return check;
    }

    private Task<Dictionary<Guid, string>> LoginNamesAsync(IEnumerable<Guid> userIds, CancellationToken cancellationToken)
    {
        var ids = userIds.Distinct().ToArray();
        return db.Users.AsNoTracking()
            .Where(u => ids.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.DisplayName, cancellationToken);
    }
}