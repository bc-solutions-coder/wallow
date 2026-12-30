using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Api.Contracts.Requests;
using Wallow.Identity.Api.Contracts.Responses;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Domain.Errors;
using Wallow.Shared.Api.Problems;
using Wallow.Shared.Kernel.Extensions;
using Wallow.Shared.Kernel.Identity.Authorization;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Identity.Api.Controllers;

[ApiController]
[ApiVersion(1)]
[Route("v{version:apiVersion}/identity/invitations")]
[Tags("Invitations")]
[Produces("application/json")]
[Consumes("application/json")]
public partial class InvitationsController(
    IInvitationService invitationService,
    IInvitationRepository invitationRepository,
    ITenantContext tenantContext) : ControllerBase
{
    private static InvitationResponse MapToResponse(Invitation invitation)
    {
        return new InvitationResponse(
            invitation.Id.Value,
            invitation.Email,
            invitation.Status.ToString(),
            invitation.ExpiresAt,
            invitation.CreatedAt,
            invitation.AcceptedByUserId);
    }
}
