using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using NSubstitute;
using Salon.Core.Identity;
using Salon.Core.Tenancy;
using Salon.Services.Staff;
using Salon.Web.Framework.Identity;

namespace Salon.Tests.Unit.Identity;

/// <summary>
/// Who the signed-in login is in the salon (ADR 0125): read from the link on the request, never from the cookie, and
/// asked of the service at most once per request however many places ask; nobody signed in, no salon in scope or a
/// subject that is not an id is nobody, without asking.
/// </summary>
public class CurrentStaffMemberTests
{
    private static readonly Guid UserId = Guid.CreateVersion7();
    private static readonly Guid TenantId = Guid.CreateVersion7();
    private static readonly LinkedPerson Anna = new(Guid.CreateVersion7(), "Anna");

    [Fact]
    public async Task A_signed_in_login_is_asked_about_once_per_request()
    {
        var links = Substitute.For<IStaffLoginService>();
        links.FindForLoginAsync(UserId, Arg.Any<CancellationToken>()).Returns(Anna);
        var current = Create(SignedIn(UserId.ToString()), TenantId, links);

        (await current.GetAsync()).ShouldBe(Anna);
        (await current.GetAsync()).ShouldBe(Anna);
        (await current.GetAsync()).ShouldBe(Anna);

        await links.Received(1).FindForLoginAsync(UserId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_login_that_belongs_to_nobody_is_nobody()
    {
        var links = Substitute.For<IStaffLoginService>();
        links.FindForLoginAsync(UserId, Arg.Any<CancellationToken>()).Returns((LinkedPerson?)null);

        (await Create(SignedIn(UserId.ToString()), TenantId, links).GetAsync()).ShouldBeNull();
    }

    [Fact]
    public async Task Nobody_signed_in_no_salon_or_an_odd_subject_is_nobody_without_asking()
    {
        var links = Substitute.For<IStaffLoginService>();

        (await Create(new ClaimsPrincipal(new ClaimsIdentity()), TenantId, links).GetAsync()).ShouldBeNull();
        (await Create(SignedIn(UserId.ToString()), null, links).GetAsync()).ShouldBeNull();
        (await Create(SignedIn("not-an-id"), TenantId, links).GetAsync()).ShouldBeNull();

        await links.DidNotReceiveWithAnyArgs().FindForLoginAsync(default, default);
    }

    private static CurrentStaffMember Create(ClaimsPrincipal user, Guid? tenantId, IStaffLoginService links)
    {
        var accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = user } };
        var tenant = Substitute.For<ITenantContext>();
        tenant.TenantId.Returns(tenantId);
        return new CurrentStaffMember(accessor, tenant, links);
    }

    private static ClaimsPrincipal SignedIn(string subject)
        => new(new ClaimsIdentity([new Claim(UserClaimTypes.Subject, subject)], "salon.auth"));
}