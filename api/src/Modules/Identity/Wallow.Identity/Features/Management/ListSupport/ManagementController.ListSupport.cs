using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Application.Interfaces;

namespace Wallow.Identity.Api.Controllers;

public partial class ManagementController
{
    /// <summary>List support requests for review.</summary>
    [HttpGet("tenants/{tenantId:guid}/products/{productId:guid}/support")]
    public Task<IReadOnlyList<SupportReview>> ListSupport(Guid tenantId, Guid productId, CancellationToken ct) =>
        directory.RequestsAsync(Actor, tenantId, productId, ct);
}
