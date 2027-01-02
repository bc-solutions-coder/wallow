using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Application.Interfaces;

namespace Wallow.Identity.Api.Controllers;

public partial class ManagementController
{
    /// <summary>Rename a tenant while retaining its permanent identifier.</summary>
    [HttpPatch("tenants/{tenantId:guid}")]
    public Task<ManagedTenant> UpdateTenant(Guid tenantId, DirectoryEntry request, CancellationToken ct) =>
        directory.UpdateTenantAsync(Actor, tenantId, request, ct);
}
