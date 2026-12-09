using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Salon.Core.Identity;
using Salon.Core.Tenancy;
using Salon.Services.Staff;

namespace Salon.Web.Framework.Identity;

/// <summary>
/// The person of the salon the signed-in login belongs to (ADR 0125), asked of <see cref="IStaffLoginService"/> once per
/// request and never kept in the sign-in cookie: a link the owner adds, changes or removes applies on that person's
/// very next request, without signing them out. Null for nobody signed in, no salon in scope, or a login that belongs
/// to nobody. Read through the tenant filter like everything else.
/// </summary>
public interface ICurrentStaffMember
{
    Task<LinkedPerson?> GetAsync(CancellationToken cancellationToken = default);
}

/// <summary>Scoped: the answer is worked out at most once per request, however many places ask (the menu asks twice).</summary>
internal sealed class CurrentStaffMember(IHttpContextAccessor httpContextAccessor, ITenantContext tenantContext, IStaffLoginService links) : ICurrentStaffMember
{
    private Task<LinkedPerson?>? _person;

    public Task<LinkedPerson?> GetAsync(CancellationToken cancellationToken = default) => _person ??= FindAsync(cancellationToken);

    private async Task<LinkedPerson?> FindAsync(CancellationToken cancellationToken)
    {
        var user = httpContextAccessor.HttpContext?.User;
        if (user?.Identity?.IsAuthenticated != true
            || tenantContext.TenantId is null
            || !Guid.TryParse(user.FindFirstValue(UserClaimTypes.Subject), out var userId))
        {
            return null;
        }

        return await links.FindForLoginAsync(userId, cancellationToken).ConfigureAwait(false);
    }
}