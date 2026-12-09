using Salon.Core.Identity;

namespace Salon.Services.Identity;

/// <summary>
/// Each person's own light or dark back office (ADR 0128), kept on their login (<see cref="User.Look"/>). Read and
/// written through the tenant filter only: a login of another salon, or one that is turned off, has no look here.
/// </summary>
public interface IOwnLookService
{
    /// <summary>The look of an active login of the current salon; <see cref="Look.Light"/> for anybody else.</summary>
    Task<Look> GetAsync(Guid userId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Keeps <paramref name="look"/> for an active login of the current salon. False, and nothing saved, when there is
    /// no such login. The security stamp stays: a look is not a security change and signs nobody out.
    /// </summary>
    Task<bool> SetAsync(Guid userId, Look look, CancellationToken cancellationToken = default);
}