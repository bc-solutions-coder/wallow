using Microsoft.EntityFrameworkCore;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Domain.Errors;
using Wallow.Identity.Infrastructure.Persistence;
using Wallow.Shared.Kernel.Domain;
using Wallow.Shared.Kernel.Identity;

namespace Wallow.Identity.Infrastructure.Services;

public sealed class DefaultMemberRoleResolver(IdentityDbContext dbContext) : IDefaultMemberRoleResolver
{
    /// <summary>
    /// Fallback role when no existing configured default is available.
    /// </summary>
    private const string BaselineMemberRoleName = "user";

    /// <summary>
    /// Normalized name used directly in the database predicate.
    /// </summary>
    private const string BaselineMemberRoleNormalizedName = "USER";

    public async Task<Guid> ResolveAsync(Guid organizationId, CancellationToken ct = default)
    {
        TenantId orgId = TenantId.Create(organizationId);

        // Enrollment may run without a tenant; select settings by organization explicitly.
        Guid? configured = await dbContext.OrganizationSettings
            .IgnoreQueryFilters()
            .Where(s => s.TenantId == orgId)
            .Select(s => s.DefaultRoleId)
            .FirstOrDefaultAsync(ct);

        if (configured is not null && await RoleExistsAsync(configured.Value, organizationId, ct))
        {
            return configured.Value;
        }

        WallowRole? baseline = await dbContext.Roles
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(r => r.TenantId == Guid.Empty && r.NormalizedName == BaselineMemberRoleNormalizedName, ct);

        if (baseline is null)
        {
            throw new BusinessRuleException(IdentityErrors.RoleNotFound, $"Role '{BaselineMemberRoleName}' does not exist");
        }

        return baseline.Id;
    }

    /// <summary>
    /// A deleted configured role falls back to the baseline role.
    /// </summary>
    private Task<bool> RoleExistsAsync(Guid roleId, Guid tenant, CancellationToken ct) =>
        dbContext.Roles.IgnoreQueryFilters().AnyAsync(r => r.Id == roleId && (r.TenantId == tenant || r.TenantId == Guid.Empty)
            && (r.NormalizedName == "USER" || (r.NormalizedName == "READER" && r.TenantId == tenant))
            && !dbContext.RoleClaims.Any(c => c.RoleId == roleId && c.ClaimType != null
                && c.ClaimType == "permission" && c.ClaimValue != null && !c.ClaimValue.EndsWith(".read")), ct);
}
