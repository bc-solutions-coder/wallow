namespace Wallow.Identity.Domain.Policies.AssignRole;

internal static class MembershipRolePolicy
{
    // Another tab can switch the active organization while a roster stays open.
    public static bool OrganizationChanged(Guid active, Guid? expected) =>
        expected.HasValue && expected.Value != active;

    public static bool IsReservedForPlatform(string? roleName)
    {
        string normalized = new string((roleName ?? string.Empty).Where(char.IsLetterOrDigit).ToArray())
            .ToLowerInvariant();

        return normalized is "globaladmin" or "isglobaladmin";
    }
}
