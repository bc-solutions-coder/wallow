using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Application.Interfaces;

namespace Wallow.Identity.Api.Controllers;

public partial class ManagementController
{
    /// <summary>Change one existing member’s tenant role.</summary>
    [HttpPut("tenants/{tenantId:guid}/members/{userId:guid}")]
    public Task UpdateMember(Guid tenantId, Guid userId, MemberRole request, [FromServices] IAdmissionDirectory admissions, CancellationToken ct) =>
        admissions.UpdateMemberAsync(Actor, tenantId, userId, request, ct);
}
