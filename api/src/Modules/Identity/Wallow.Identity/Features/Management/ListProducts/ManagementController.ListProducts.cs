using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Application.Interfaces;

namespace Wallow.Identity.Api.Controllers;

public partial class ManagementController
{
    /// <summary>List products that the signed-in administrator can manage.</summary>
    [HttpGet("tenants/{tenantId:guid}/products")]
    public Task<IReadOnlyList<ManagedProduct>> ListProducts(Guid tenantId, CancellationToken ct) =>
        directory.ProductsAsync(Actor, tenantId, ct);
}
