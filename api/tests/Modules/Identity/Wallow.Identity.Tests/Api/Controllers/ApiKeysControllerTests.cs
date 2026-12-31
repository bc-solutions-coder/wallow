using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Api.Controllers;
using Wallow.Identity.Application.ApiKeys.CreateApiKey;
using Wallow.Identity.Application.Interfaces;
using Wallow.Shared.Contracts.Identity;
using Wallow.Shared.Kernel.Identity.Authorization;
using Wallow.Shared.Kernel.MultiTenancy;
using Wallow.Tests.Common.Helpers;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class ApiKeysControllerTests
{
    private static readonly string[] _storageReadScope = ["storage.read"];
    private static readonly string[] _twoScopes = ["storage.read", "inquiries.write"];
    private readonly IApiKeyService _apiKeyService;
    private readonly IScopeSubsetValidator _scopeSubsetValidator = Substitute.For<IScopeSubsetValidator>();
    private readonly ITenantContext _tenantContext;
    private readonly Wallow.Shared.Kernel.Services.ICurrentUserService _currentUserService;
    private readonly ApiKeysController _controller;
    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _tenantId = Guid.NewGuid();

    public ApiKeysControllerTests()
    {
        _apiKeyService = Substitute.For<IApiKeyService>();
        _tenantContext = Substitute.For<ITenantContext>();
        _tenantContext.TenantId.Returns(new Shared.Kernel.Identity.TenantId(_tenantId));
        _currentUserService = Substitute.For<Wallow.Shared.Kernel.Services.ICurrentUserService>();
        _currentUserService.GetCurrentUserId().Returns(_userId);

        _controller = new ApiKeysController(_apiKeyService,
            new CreateApiKeyWorkflow(_apiKeyService, _scopeSubsetValidator), _tenantContext, _currentUserService);

        ClaimsPrincipal user = new(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, _userId.ToString()),
            new Claim("permission", PermissionType.StorageRead),
            new Claim("permission", PermissionType.StorageWrite)
        }, "TestAuth"));
        _controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = user, RequestServices = ProblemTestServices.Build() }
        };
    }
}
