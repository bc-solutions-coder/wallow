using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Wallow.Inquiries.Api.Contracts;
using Wallow.Inquiries.Application.DTOs;
using Wallow.Shared.Kernel.Extensions;
using Wallow.Shared.Kernel.MultiTenancy;
using Wolverine;

namespace Wallow.Inquiries.Api.Controllers;

[ApiController]
[ApiVersion(1)]
[Route("v{version:apiVersion}/inquiries")]
[Authorize]
[Tags("Inquiries")]
[Produces("application/json")]
[Consumes("application/json")]
public partial class InquiriesController(IMessageBus bus, ITenantContext tenantContext, ILogger<InquiriesController> logger) : ControllerBase
{
    private string? ExtractSubmitterId()
    {
        string? azp = User.GetClientId();
        if (azp is not null && azp.StartsWith("sa-", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return User.GetUserId();
    }

    private static InquiryResponse ToInquiryResponse(InquiryDto dto) => new(
        dto.Id,
        dto.Name,
        dto.Email,
        dto.Phone,
        dto.Company,
        dto.SubmitterId,
        dto.ProjectType,
        dto.BudgetRange,
        dto.Timeline,
        dto.Message,
        dto.Status,
        dto.CreatedAt.UtcDateTime,
        dto.UpdatedAt ?? dto.CreatedAt.UtcDateTime);

    private static InquiryCommentResponse ToInquiryCommentResponse(InquiryCommentDto dto) => new(
        dto.Id,
        dto.InquiryId,
        dto.AuthorId,
        dto.AuthorName,
        dto.Content,
        dto.IsInternal,
        dto.CreatedAt.UtcDateTime);

    [LoggerMessage(Level = LogLevel.Information, Message = "Inquiry {InquiryId} created by user {SubmitterId} under tenant {TenantId}")]
    private partial void LogInquiryCreated(Guid inquiryId, string? submitterId, Guid tenantId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Fetching inquiry {InquiryId} for user {UserId} under tenant {TenantId}")]
    private partial void LogFetchingInquiry(Guid inquiryId, string? userId, Guid tenantId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Inquiry {InquiryId} not found for user {UserId} under tenant {TenantId} — not in database (wrong tenant or does not exist)")]
    private partial void LogInquiryNotFound(Guid inquiryId, string? userId, Guid tenantId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Inquiry {InquiryId} access denied for user {UserId} — no InquiriesRead permission, submitterId {SubmitterId} does not match inquiry submitter {InquirySubmitterId}")]
    private partial void LogInquiryAccessDenied(Guid inquiryId, string? userId, string? submitterId, string? inquirySubmitterId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Fetching comments for inquiry {InquiryId} by user {UserId} under tenant {TenantId}, hasReadPermission={HasReadPermission}, includeInternal={IncludeInternal}")]
    private partial void LogFetchingComments(Guid inquiryId, string? userId, Guid tenantId, bool hasReadPermission, bool includeInternal);

    [LoggerMessage(Level = LogLevel.Information, Message = "Returning {CommentCount} comments for inquiry {InquiryId} to user {UserId}, includeInternal={IncludeInternal}")]
    private partial void LogCommentsReturned(Guid inquiryId, string? userId, int commentCount, bool includeInternal);
}
