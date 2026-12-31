using Wallow.Identity.Domain.Policies.AssignRole;

namespace Wallow.Identity.Tests.Features.Users.AssignRole;

public sealed class MembershipRolePolicyTests
{
    [Fact]
    public void OnlyAnExplicitDifferentOrganizationBlocksAnEdit()
    {
        Guid active = Guid.NewGuid();
        MembershipRolePolicy.OrganizationChanged(active, null).Should().BeFalse();
        MembershipRolePolicy.OrganizationChanged(active, active).Should().BeFalse();
        MembershipRolePolicy.OrganizationChanged(active, Guid.NewGuid()).Should().BeTrue();
    }

    [Theory]
    [InlineData("is_Global-admin", true)]
    [InlineData(" Global ADMIN ", true)]
    [InlineData("global-admin2", false)]
    [InlineData("admin", false)]
    [InlineData(null, false)]
    public void PlatformRolesCannotBeGrantedAsOrganizationRoles(string? name, bool reserved) =>
        MembershipRolePolicy.IsReservedForPlatform(name).Should().Be(reserved);
}
