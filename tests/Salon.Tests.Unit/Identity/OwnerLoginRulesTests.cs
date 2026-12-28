using Salon.Core.Identity;

namespace Salon.Tests.Unit.Identity;

/// <summary>The salon always keeps at least one active owner login (ADR 0076), whichever page switches a login off (ADR 0162).</summary>
public class OwnerLoginRulesTests
{
    [Fact]
    public void The_only_active_owner_is_the_last_one_whoever_else_signs_in()
    {
        var owner = Login(Role.Owner);
        var logins = new[] { owner, Login(Role.Owner, active: false), Login(Role.Manager) };

        OwnerLoginRules.IsLastActiveOwner(logins, owner.Id).ShouldBeTrue();
        OwnerLoginRules.IsLastActiveOwner(logins, logins[1].Id).ShouldBeFalse("it is off already");
        OwnerLoginRules.IsLastActiveOwner(logins, logins[2].Id).ShouldBeFalse("not an owner");
        OwnerLoginRules.IsLastActiveOwner(logins, Guid.NewGuid()).ShouldBeFalse("no such login");
    }

    [Fact]
    public void With_two_active_owners_neither_is_the_last()
    {
        var logins = new[] { Login(Role.Owner), Login(Role.Owner) };

        logins.ShouldAllBe(u => !OwnerLoginRules.IsLastActiveOwner(logins, u.Id));
    }

    private static User Login(Role role, bool active = true) => new()
    {
        Email = $"{Guid.NewGuid():N}@example.com",
        DisplayName = role.ToString(),
        PasswordHash = string.Empty,
        SecurityStamp = string.Empty,
        Role = role,
        IsActive = active,
    };
}
