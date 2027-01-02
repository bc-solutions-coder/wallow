using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Application.Interfaces;

namespace Wallow.Identity.Api.Controllers;

public partial class ManagementController
{
    /// <summary>Create a product within an administered tenant.</summary>
    [HttpPost("tenants/{tenantId:guid}/products")]
    public Task<ManagedProduct> CreateProduct(Guid tenantId, DirectoryEntry request, CancellationToken ct) =>
        directory.CreateProductAsync(Actor, tenantId, request, ct);
}
