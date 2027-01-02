using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Application.Interfaces;

namespace Wallow.Identity.Api.Controllers;

public partial class ManagementController
{
    /// <summary>Issue a bounded invitation. Renewing a link cannot change its role, recipient, issuer or product.</summary>
    [HttpPost("tenants/{tenantId:guid}/invitations")]
    public Task<ManagedInvitation> Invite(Guid tenantId, InviteRecipient request, [FromServices] IAdmissionDirectory admissions, CancellationToken ct) =>
        admissions.InviteAsync(Actor, tenantId, request, ct);
}
