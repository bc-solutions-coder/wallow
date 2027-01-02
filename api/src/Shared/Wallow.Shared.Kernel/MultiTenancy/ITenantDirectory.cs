using Microsoft.AspNetCore.Http;
using Wallow.Shared.Kernel.Identity;

namespace Wallow.Shared.Kernel.MultiTenancy;

/// <summary>Identity rechecks credentials and owner state before business services are resolved.</summary>
public interface ITenantDirectory
{
    Task<TenantAuthority?> VerifyRequestAsync(HttpContext context, CancellationToken cancellationToken);
    Task<string?> VerifyWorkerAsync(TenantId tenantId, Guid? productId, TenantLifecycle? lifecycle, CancellationToken cancellationToken, Guid? recipientId = null);
}
