using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Application.Interfaces;

namespace Wallow.Identity.Api.Controllers;

public partial class ManagementController
{
    /// <summary>Request time-limited support review for one product.</summary>
    [HttpPost("tenants/{tenantId:guid}/products/{productId:guid}/support")]
    public Task<SupportReview> RequestSupport(Guid tenantId, Guid productId, SupportReason request, CancellationToken ct) =>
        directory.RequestAsync(Actor, tenantId, productId, request, ct);
}
