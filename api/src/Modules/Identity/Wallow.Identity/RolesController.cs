using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Application.Interfaces;

namespace Wallow.Identity.Api.Controllers;

[ApiController]
[ApiVersion(1)]
[Route("v{version:apiVersion}/identity/roles")]
[Authorize]
[Tags("Roles")]
[Produces("application/json")]
[Consumes("application/json")]
public partial class RolesController(IRoleCatalog roleCatalog, IRolePermissionLookup rolePermissionLookup) : ControllerBase;
