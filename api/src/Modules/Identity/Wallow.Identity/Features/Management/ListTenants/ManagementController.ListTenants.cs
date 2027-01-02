using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Application.Interfaces;

namespace Wallow.Identity.Api.Controllers;

public partial class ManagementController
{
    /// <summary>List the tenants visible to the signed-in operator or administrator.</summary>
    [HttpGet("tenants")]
    public Task<TenantDirectoryView> ListTenants(CancellationToken ct) =>
        directory.TenantsAsync(Actor, ct);
}
