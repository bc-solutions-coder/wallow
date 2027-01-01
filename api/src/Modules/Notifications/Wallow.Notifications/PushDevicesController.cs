using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Notifications.Api.Contracts.Push;
using Wallow.Notifications.Application.Channels.Push.DTOs;
using Wallow.Shared.Kernel.MultiTenancy;
using Wallow.Shared.Kernel.Services;
using Wolverine;

namespace Wallow.Notifications.Api.Controllers;

[ApiController]
[ApiVersion(1)]
[Route("v{version:apiVersion}/push")]
[Authorize]
[Tags("Push Devices")]
[Produces("application/json")]
[Consumes("application/json")]
public partial class PushDevicesController(
    IMessageBus bus,
    ICurrentUserService currentUserService,
    ITenantContext tenantContext,
    Application.Channels.Push.Interfaces.IWebPushConfiguration webPushConfiguration,
    Application.Channels.Push.Interfaces.IManagedPushQueue managedQueue) : ControllerBase
{
    private static DeviceRegistrationResponse ToResponse(DeviceRegistrationDto dto) => new(
        dto.Id,
        dto.UserId,
        dto.Platform,
        dto.Token,
        dto.IsActive,
        dto.RegisteredAt, dto.SigningKeyId);
}
