using Microsoft.AspNetCore.Authorization;
using Wallow.Shared.Kernel.Identity.Authorization;

namespace Wallow.Identity.Infrastructure.Authorization;

public class PermissionAuthorizationHandler : AuthorizationHandler<PermissionRequirement>
{
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        PermissionRequirement requirement)
    {
        // A tenant permission, including one on an old token or personal key, cannot mutate a global account.
        if (requirement.Permission is PermissionType.UsersCreate or PermissionType.UsersUpdate)
        {
            context.Fail();
            return Task.CompletedTask;
        }

        IEnumerable<string> permissions = context.User.Claims
            .Where(c => c.Type == "permission")
            .Select(c => c.Value);

        if (permissions.Contains(requirement.Permission))
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}
