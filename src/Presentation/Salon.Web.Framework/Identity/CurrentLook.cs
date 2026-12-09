using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Salon.Core.Identity;
using Salon.Core.Tenancy;
using Salon.Services.Identity;

namespace Salon.Web.Framework.Identity;

/// <summary>
/// The look the signed-in person chose for their own back office (ADR 0128), asked of <see cref="IOwnLookService"/>
/// once per request and never kept in the sign-in cookie, like <see cref="ICurrentStaffMember"/>: a choice made on one
/// device shows on the next request of every other. <see cref="Look.Light"/> for nobody signed in, no salon in scope,
/// a cookie of another salon, or a login that is turned off.
/// </summary>
public interface ICurrentLook
{
    Task<Look> GetAsync(CancellationToken cancellationToken = default);
}

/// <summary>Scoped: worked out at most once per request, however many places ask.</summary>
internal sealed class CurrentLook(IHttpContextAccessor httpContextAccessor, ITenantContext tenantContext, IOwnLookService looks) : ICurrentLook
{
    private Task<Look>? _look;

    public Task<Look> GetAsync(CancellationToken cancellationToken = default) => _look ??= FindAsync(cancellationToken);

    private async Task<Look> FindAsync(CancellationToken cancellationToken)
    {
        var user = httpContextAccessor.HttpContext?.User;
        if (user?.Identity?.IsAuthenticated != true
            || tenantContext.TenantId is not { } tenantId
            || !Guid.TryParse(user.FindFirstValue(UserClaimTypes.TenantId), out var claimedTenant)
            || claimedTenant != tenantId
            || !Guid.TryParse(user.FindFirstValue(UserClaimTypes.Subject), out var userId))
        {
            return Look.Light;
        }

        return await looks.GetAsync(userId, cancellationToken).ConfigureAwait(false);
    }
}