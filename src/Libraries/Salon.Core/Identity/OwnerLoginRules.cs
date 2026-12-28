namespace Salon.Core.Identity;

/// <summary>
/// The salon always keeps at least one active owner login (ADR 0076): the last one can be neither demoted nor switched
/// off, whichever page asks.
/// </summary>
public static class OwnerLoginRules
{
    /// <summary>True when <paramref name="userId"/> is an active owner login and <paramref name="logins"/> holds no other.</summary>
    public static bool IsLastActiveOwner(IReadOnlyCollection<User> logins, Guid userId)
    {
        ArgumentNullException.ThrowIfNull(logins);
        var owners = logins.Where(u => u is { IsActive: true, Role: Role.Owner }).ToArray();
        return owners.Length == 1 && owners[0].Id == userId;
    }
}
