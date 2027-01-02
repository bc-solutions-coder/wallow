using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Application.Interfaces;

namespace Wallow.Identity.Api.Controllers;

public partial class ManagementController
{
    /// <summary>Create a tenant without joining it or granting business access.</summary>
    [HttpPost("tenants")]
    public Task<ManagedTenant> CreateTenant(DirectoryEntry request, CancellationToken ct) =>
        directory.CreateTenantAsync(Actor, request, ct);
}
