using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Application.Interfaces;
using Wolverine;

namespace Wallow.Identity.Api.Controllers;

[ApiController]
[ApiVersion(1)]
[Route("v{version:apiVersion}/identity/setup")]
[AllowAnonymous]
[Tags("Setup")]
[Produces("application/json")]
[Consumes("application/json")]
public partial class SetupController(IMessageBus messageBus, IOrganizationService organizationService) : ControllerBase;
