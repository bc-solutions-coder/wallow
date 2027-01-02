using Microsoft.EntityFrameworkCore;
using Wallow.Identity.Application.Queries.IsSetupRequired;
using Wallow.Identity.Infrastructure.Persistence;

namespace Wallow.Identity.Infrastructure.Services;

/// <summary>Only an uninitialized installation accepts anonymous setup.</summary>
public sealed class SetupStatusChecker(IdentityDbContext context) : ISetupStatusChecker
{
    public async Task<bool> IsSetupRequiredAsync(CancellationToken ct = default) =>
        !await context.Installations.AnyAsync(ct);
}
