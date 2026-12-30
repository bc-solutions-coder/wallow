using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Wallow.Identity.Application.Interfaces;
using Wallow.Shared.Contracts.Identity;
using Wallow.Shared.Kernel.MultiTenancy;
using Wallow.Shared.Kernel.Services;

namespace Wallow.Identity.Api.Controllers;

/// <summary>
/// Manages API keys owned by a user in the selected organization.
/// </summary>
[ApiController]
[ApiVersion(1)]
[Route("v{version:apiVersion}/identity/auth/keys")]
[Authorize]
public sealed partial class ApiKeysController(IApiKeyService apiKeyService, IScopeSubsetValidator scopeSubsetValidator, ITenantContext tenantContext, ICurrentUserService currentUserService, IConfiguration configuration) : ControllerBase;
