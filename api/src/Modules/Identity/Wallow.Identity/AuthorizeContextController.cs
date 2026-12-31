using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Wallow.Identity.Application.Interfaces;

namespace Wallow.Identity.Api.Controllers;

/// <summary>
/// Returns client branding and scope descriptions for a local authorize return URL
/// whose redirect_uri matches a registered client redirect. This does not authenticate a transaction.
/// </summary>
[ApiController]
[ApiVersion(1)]
[Route("v{version:apiVersion}/identity/auth/authorize-context")]
[Authorize]
[EnableRateLimiting("auth")]
[Tags("Authorize Context")]
[Produces("application/json")]
public partial class AuthorizeContextController(IAuthorizeContextService authorizeContextService) : ControllerBase
{
    private const string AuthorizePathSuffix = "/connect/authorize";
}
