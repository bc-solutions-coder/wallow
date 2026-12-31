using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;

namespace Wallow.Identity.Infrastructure.Services;

/// <summary>Reads global role definitions independently of a user's tenant memberships.</summary>
public sealed class RoleCatalog(RoleManager<WallowRole> roleManager) : IRoleCatalog
{
    public async Task<IReadOnlyList<string?>> GetNamesAsync(CancellationToken ct) =>
        await roleManager.Roles.Select(role => role.Name).ToListAsync(ct);
}
