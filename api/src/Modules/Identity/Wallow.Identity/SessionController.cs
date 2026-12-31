using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Application.Interfaces;

namespace Wallow.Identity.Api.Controllers;

[ApiController]
[Authorize]
[ApiVersion(1)]
[Route("v{version:apiVersion}/identity/sessions")]
public sealed partial class SessionController(ISessionService sessionService) : ControllerBase;
