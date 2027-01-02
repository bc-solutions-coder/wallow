using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Wallow.Identity.Infrastructure.MultiTenancy;
using Wallow.Identity.Infrastructure.Persistence;
using Wallow.Shared.Kernel.Extensions;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Tests.Common.Helpers;

// The synthetic authentication handler has no OAuth registration. Its owner must still exist.
internal sealed class TestTenantDirectory(IDbContextFactory<IdentityDbContext> factory) : ITenantDirectory
{
    private readonly TenantDirectory _directory = new(factory);

    public async Task<TenantAuthority?> VerifyRequestAsync(HttpContext context, CancellationToken cancellationToken)
    {
        if (context.User.Identity?.AuthenticationType != "Test")
        {
            return await _directory.VerifyRequestAsync(context, cancellationToken);
        }

        if (!Guid.TryParse(context.User.GetTenantId(), out Guid tenantId)
            || !Guid.TryParse(context.User.FindFirst("product_id")?.Value, out Guid productId)
            || !Guid.TryParse(context.User.GetUserId(), out Guid userId))
        {
            return null;
        }

        TenantId owner = TenantId.Create(tenantId);
        string? name = await _directory.VerifyWorkerAsync(owner, productId, null, cancellationToken);
        return name is null ? null : new TenantAuthority(owner, name, productId, userId, $"user:{userId:D}");
    }

    public Task<string?> VerifyWorkerAsync(TenantId tenantId, Guid? productId, TenantLifecycle? lifecycle, CancellationToken cancellationToken, Guid? recipientId = null) =>
        _directory.VerifyWorkerAsync(tenantId, productId, lifecycle, cancellationToken, recipientId);
}
