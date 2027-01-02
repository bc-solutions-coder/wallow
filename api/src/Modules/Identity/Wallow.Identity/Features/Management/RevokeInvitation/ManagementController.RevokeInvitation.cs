using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Application.Interfaces;

namespace Wallow.Identity.Api.Controllers;

public partial class ManagementController
{
    /// <summary>Revoke an invitation under the same authority needed for issuance.</summary>
    [HttpDelete("tenants/{tenantId:guid}/invitations/{invitationId:guid}")]
    public Task RevokeInvitation(Guid tenantId, Guid invitationId, [FromServices] IAdmissionDirectory admissions, CancellationToken ct) =>
        admissions.RevokeInvitationAsync(Actor, tenantId, invitationId, ct);
}
