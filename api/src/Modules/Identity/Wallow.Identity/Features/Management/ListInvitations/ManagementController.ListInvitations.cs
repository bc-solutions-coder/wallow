using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Application.Interfaces;

namespace Wallow.Identity.Api.Controllers;

public partial class ManagementController
{
    /// <summary>List invitations visible to the current administrator, without bearer tokens.</summary>
    [HttpGet("tenants/{tenantId:guid}/invitations")]
    public Task<IReadOnlyList<ManagedInvitation>> ListInvitations(Guid tenantId, Guid? productId, [FromServices] IAdmissionDirectory admissions, CancellationToken ct) =>
        admissions.InvitationsAsync(Actor, tenantId, productId, ct);
}
