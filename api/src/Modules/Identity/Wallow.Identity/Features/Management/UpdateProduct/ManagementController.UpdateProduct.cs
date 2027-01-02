using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Application.Interfaces;

namespace Wallow.Identity.Api.Controllers;

public partial class ManagementController
{
    /// <summary>Rename a product without changing its parent.</summary>
    [HttpPatch("tenants/{tenantId:guid}/products/{productId:guid}")]
    public Task<ManagedProduct> UpdateProduct(Guid tenantId, Guid productId, DirectoryEntry request, CancellationToken ct) =>
        directory.UpdateProductAsync(Actor, tenantId, productId, request, ct);
}
