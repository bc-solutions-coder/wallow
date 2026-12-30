using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Shared.Kernel.MultiTenancy;
using Wolverine;

namespace Wallow.Notifications.Api.Controllers;

[Authorize]
[ApiController]
[ApiVersion(1)]
[Route("v{version:apiVersion}/admin/push/config")]
[Tags("Admin - Push Configuration")]
[Produces("application/json")]
public partial class PushConfigurationController(IMessageBus bus, ITenantContext tenantContext, Application.Channels.Push.Interfaces.IWebPushConfiguration webPushConfiguration) : ControllerBase;
