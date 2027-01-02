using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Errors;
using Wallow.Shared.Kernel.Domain;
using Wallow.Shared.Kernel.Extensions;
using Wallow.Shared.Kernel.Identity.Authorization;

namespace Wallow.Identity.Api.Controllers;

[ApiController]
[ApiVersion(1)]
[Route("v{version:apiVersion}/identity/management")]
[Authorize]
[ManagementOnly]
[AllowWithoutOrganization]
[Tags("Management")]
[Produces("application/json")]
[Consumes("application/json")]
public partial class ManagementController(IManagementDirectory directory) : ControllerBase
{
    private Guid Actor => Guid.TryParse(User.GetUserId(), out Guid actor) && actor != Guid.Empty
        ? actor
        : throw new ForbiddenAccessException(IdentityErrors.OperatorRequired);
}
