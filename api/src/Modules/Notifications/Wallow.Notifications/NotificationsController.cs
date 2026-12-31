using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Notifications.Api.Contracts.InApp.Responses;
using Wallow.Notifications.Application.Channels.InApp.DTOs;
using Wallow.Shared.Kernel.Services;
using Wolverine;

namespace Wallow.Notifications.Api.Controllers;

[ApiController]
[ApiVersion(1)]
[Route("v{version:apiVersion}/notifications")]
[Authorize]
[Tags("Notifications")]
[Produces("application/json")]
[Consumes("application/json")]
public partial class NotificationsController(IMessageBus bus, ICurrentUserService currentUserService) : ControllerBase
{
    private static NotificationResponse ToResponse(NotificationDto dto) => new(
        dto.Id,
        dto.UserId,
        dto.Type,
        dto.Title,
        dto.Message,
        dto.IsRead,
        dto.ReadAt,
        dto.ActionUrl,
        dto.CreatedAt,
        dto.UpdatedAt);
}
