using Salon.Core.Identity;

namespace Salon.Services.Identity;

/// <summary>
/// Manages the current tenant's users (ADR 0009). Every change that affects an existing session (password, role,
/// deactivation) rotates the security stamp, so the cookie-validation hook ends those sessions.
/// </summary>
public interface IUserService
{
    /// <summary>The shortest password a login may have, checked wherever one is set.</summary>
    public const int MinPasswordLength = 8;

    /// <summary>
    /// Creates a user in the current tenant. The email is trimmed and lower-cased; a duplicate within the tenant throws
    /// <see cref="InvalidOperationException"/>, an invalid argument <see cref="ArgumentException"/>.
    /// </summary>
    Task<User> CreateAsync(string email, string displayName, string password, Role role, CancellationToken cancellationToken = default);

    /// <summary>Case-insensitive lookup within the current tenant; null when there is no such user.</summary>
    Task<User?> FindByEmailAsync(string email, CancellationToken cancellationToken = default);

    Task<User?> FindByIdAsync(Guid userId, CancellationToken cancellationToken = default);

    /// <summary>Sets a new password and spends every open link to this login, a reset or an invitation (ADR 0148).</summary>
    Task SetPasswordAsync(Guid userId, string password, CancellationToken cancellationToken = default);

    Task SetRoleAsync(Guid userId, Role role, CancellationToken cancellationToken = default);

    /// <summary>Turns a login off and spends every open link to it.</summary>
    Task DeactivateAsync(Guid userId, CancellationToken cancellationToken = default);

    /// <summary>Turns a login back on; the stamp rotates like every other security change.</summary>
    Task ReactivateAsync(Guid userId, CancellationToken cancellationToken = default);

    /// <summary>Every login of the current tenant, active and not, owners first then by name.</summary>
    Task<IReadOnlyList<User>> ListAsync(CancellationToken cancellationToken = default);
}