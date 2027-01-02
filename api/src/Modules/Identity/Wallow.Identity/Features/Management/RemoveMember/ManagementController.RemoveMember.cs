using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Application.Interfaces;

namespace Wallow.Identity.Api.Controllers;

public partial class ManagementController
{
    /// <summary>Remove one membership and its product grants.</summary>
    [HttpDelete("tenants/{tenantId:guid}/members/{userId:guid}")]
    public Task RemoveMember(Guid tenantId, Guid userId, [FromServices] IAdmissionDirectory admissions, CancellationToken ct) =>
        admissions.RemoveMemberAsync(Actor, tenantId, userId, ct);
}
