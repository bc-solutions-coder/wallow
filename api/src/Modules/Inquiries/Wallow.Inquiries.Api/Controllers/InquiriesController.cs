using System.Diagnostics;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Wallow.Inquiries.Api.Contracts;
using Wallow.Inquiries.Application.Commands.AddInquiryComment;
using Wallow.Inquiries.Application.Commands.SubmitInquiry;
using Wallow.Inquiries.Application.Commands.UpdateInquiryStatus;
using Wallow.Inquiries.Application.DTOs;
using Wallow.Inquiries.Application.Queries.GetInquiries;
using Wallow.Inquiries.Application.Queries.GetInquiryById;
using Wallow.Inquiries.Application.Queries.GetInquiryComments;
using Wallow.Inquiries.Application.Queries.GetSubmittedInquiries;
using Wallow.Inquiries.Application.Telemetry;
using Wallow.Inquiries.Domain.Enums;
using Wallow.Inquiries.Domain.Identity;
using Wallow.Shared.Api.Extensions;
using Wallow.Shared.Kernel.Extensions;
using Wallow.Shared.Kernel.Identity.Authorization;
using Wallow.Shared.Kernel.MultiTenancy;
using Wallow.Shared.Kernel.Results;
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

    /// <summary>
    /// Submit an inquiry.
    /// </summary>
    /// <remarks>
    /// Requires InquiriesWrite and creates an inquiry with status New in the current tenant. Human callers are
    /// recorded as the submitter; service-account submissions have no submitter association. Returns the saved
    /// inquiry after validating the contact details and required project information.
    /// </remarks>
    [HttpPost]
    [HasPermission(PermissionType.InquiriesWrite)]
    [ProducesResponseType(typeof(InquiryResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> Submit(
        [FromBody] SubmitInquiryRequest request,
        CancellationToken cancellationToken)
    {
        string? submitterId = ExtractSubmitterId();

        SubmitInquiryCommand command = new(
            request.Name,
            request.Email,
            request.Phone,
            request.Company,
            submitterId,
            request.ProjectType,
            request.BudgetRange,
            request.Timeline,
            request.Message);

        using Activity? activity = InquiryTelemetry.ActivitySource.StartActivity("inquiry.submit");
        InquirySubmissionOutcome outcome = InquirySubmissionOutcome.Failed;
        try
        {
            Result<InquiryDto> result = await bus.InvokeAsync<Result<InquiryDto>>(command, cancellationToken);
            outcome = result.IsSuccess ? InquirySubmissionOutcome.Accepted : InquirySubmissionOutcome.Rejected;
            if (result.IsSuccess) { LogInquiryCreated(); }
            return result.Map(ToInquiryResponse).ToActionResult();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            outcome = InquirySubmissionOutcome.Cancelled;
            throw;
        }
        finally
        {
            InquiryTelemetry.Complete(activity, outcome);
        }
    }

    /// <summary>
    /// List tenant inquiries.
    /// </summary>
    /// <remarks>
    /// Requires InquiriesRead in the current tenant. Returns an unpaginated list ordered newest first,
    /// optionally filtered by status. An empty or unrecognized status string applies no filter.
    /// </remarks>
    /// <param name="status">Optional status name, matched case-insensitively. Unrecognized text is ignored.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    [HttpGet]
    [HasPermission(PermissionType.InquiriesRead)]
    [ProducesResponseType(typeof(IReadOnlyList<InquiryResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetAll(
        [FromQuery] string? status,
        CancellationToken cancellationToken)
    {
        InquiryStatus? parsedStatus = null;
        if (!string.IsNullOrWhiteSpace(status) && Enum.TryParse<InquiryStatus>(status, ignoreCase: true, out InquiryStatus parsed))
        {
            parsedStatus = parsed;
        }

        Result<IReadOnlyList<InquiryDto>> result = await bus.InvokeAsync<Result<IReadOnlyList<InquiryDto>>>(
            new GetInquiriesQuery(parsedStatus), cancellationToken);

        return result.Map(inquiries =>
            (IReadOnlyList<InquiryResponse>)inquiries.Select(ToInquiryResponse).ToList())
            .ToActionResult();
    }

    /// <summary>
    /// List inquiries submitted by the current user.
    /// </summary>
    /// <remarks>
    /// Requires authentication and returns the current user's inquiries in the current tenant, newest first.
    /// Does not require InquiriesRead. Service accounts and callers without a user identifier receive an empty
    /// list.
    /// </remarks>
    [HttpGet("submitted")]
    [ProducesResponseType(typeof(IReadOnlyList<InquiryResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetSubmitted(CancellationToken cancellationToken)
    {
        string? submitterId = ExtractSubmitterId();
        if (submitterId is null)
        {
            return Ok(Array.Empty<InquiryResponse>());
        }

        Result<IReadOnlyList<InquiryDto>> result = await bus.InvokeAsync<Result<IReadOnlyList<InquiryDto>>>(
            new GetSubmittedInquiriesQuery(submitterId), cancellationToken);

        return result.Map(inquiries =>
            (IReadOnlyList<InquiryResponse>)inquiries.Select(ToInquiryResponse).ToList())
            .ToActionResult();
    }

    /// <summary>
    /// Get an inquiry.
    /// </summary>
    /// <remarks>
    /// Requires authentication in the current tenant. Callers with InquiriesRead can read any inquiry in that
    /// tenant; other callers can read only inquiries associated with them as submitter. Returns 404 for an
    /// unknown or inaccessible inquiry.
    /// </remarks>
    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(InquiryResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetById(Guid id, CancellationToken cancellationToken)
    {
        string? userId = User.GetUserId();
        Guid currentTenantId = tenantContext.TenantId.Value;

        LogFetchingInquiry(id, userId, currentTenantId);

        Result<InquiryDto> result = await bus.InvokeAsync<Result<InquiryDto>>(
            new GetInquiryByIdQuery(id), cancellationToken);

        if (!result.IsSuccess)
        {
            LogInquiryNotFound(id, userId, currentTenantId);
            return result.Map(ToInquiryResponse).ToActionResult();
        }

        bool hasReadPermission = User.GetPermissions().Contains(PermissionType.InquiriesRead);

        if (!hasReadPermission)
        {
            string? submitterId = ExtractSubmitterId();
            if (submitterId is null || result.Value.SubmitterId != submitterId)
            {
                LogInquiryAccessDenied(id, userId, submitterId, result.Value.SubmitterId);
                return NotFound();
            }
        }

        return result.Map(ToInquiryResponse).ToActionResult();
    }

    /// <summary>
    /// Advance an inquiry's status.
    /// </summary>
    /// <remarks>
    /// Requires InquiriesWrite in the current tenant and returns the updated inquiry. Status names are
    /// case-insensitive, and only New to Reviewed, Reviewed to Contacted, and Contacted to Closed transitions
    /// are allowed. Invalid transitions are rejected, including repeated or backward transitions; an unknown
    /// inquiry returns 404.
    /// </remarks>
    [HttpPatch("{id:guid}/status")]
    [HasPermission(PermissionType.InquiriesWrite)]
    [ProducesResponseType(typeof(InquiryResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateStatus(
        Guid id,
        [FromBody] UpdateInquiryStatusRequest request,
        CancellationToken cancellationToken)
    {
        if (!Enum.TryParse<InquiryStatus>(request.NewStatus, ignoreCase: true, out InquiryStatus newStatus))
        {
            ModelState.AddModelError(nameof(request.NewStatus), $"Invalid status value: '{request.NewStatus}'.");
            return ValidationProblem(ModelState);
        }

        Result<InquiryDto> result = await bus.InvokeAsync<Result<InquiryDto>>(
            new UpdateInquiryStatusCommand(id, newStatus), cancellationToken);

        return result.Map(ToInquiryResponse).ToActionResult();
    }

    /// <summary>
    /// Add a comment to an inquiry.
    /// </summary>
    /// <remarks>
    /// Requires InquiriesWrite in the current tenant. Records the caller as author and returns the new comment
    /// identifier. Content must be nonempty and at most 5,000 characters; internal comments are hidden from
    /// submitters without InquiriesRead.
    /// </remarks>
    [HttpPost("{id:guid}/comments")]
    [HasPermission(PermissionType.InquiriesWrite)]
    [ProducesResponseType(typeof(InquiryCommentCreatedResponse), StatusCodes.Status201Created)]
    public async Task<IActionResult> AddComment(
        Guid id,
        [FromBody] AddInquiryCommentRequest request,
        CancellationToken cancellationToken)
    {
        string authorId = User.GetUserId() ?? string.Empty;
        string authorName = User.GetDisplayName() ?? "Unknown";

        AddInquiryCommentCommand command = new(
            InquiryId.Create(id),
            authorId,
            authorName,
            request.Content,
            request.IsInternal);

        Result<InquiryCommentId> result = await bus.InvokeAsync<Result<InquiryCommentId>>(command, cancellationToken);

        if (result.IsFailure)
        {
            return result.ToActionResult();
        }

        return Created(
            $"{id}/comments/{result.Value.Value}",
            new InquiryCommentCreatedResponse(result.Value.Value));
    }

    /// <summary>
    /// List an inquiry's comments.
    /// </summary>
    /// <remarks>
    /// Requires authentication in the current tenant and returns comments oldest first. Callers with
    /// InquiriesRead receive internal and public comments; other callers must be the inquiry's submitter and
    /// receive public comments only. Submitters receive 404 for unknown or inaccessible inquiries; readers
    /// receive an empty list when no comments match.
    /// </remarks>
    [HttpGet("{id:guid}/comments")]
    [ProducesResponseType(typeof(IReadOnlyList<InquiryCommentResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetComments(Guid id, CancellationToken cancellationToken)
    {
        bool hasReadPermission = User.GetPermissions().Contains(PermissionType.InquiriesRead);

        if (!hasReadPermission)
        {
            string? submitterId = ExtractSubmitterId();
            if (submitterId is null)
            {
                return NotFound();
            }

            Result<InquiryDto> inquiryResult = await bus.InvokeAsync<Result<InquiryDto>>(
                new GetInquiryByIdQuery(id), cancellationToken);

            if (!inquiryResult.IsSuccess || inquiryResult.Value.SubmitterId != submitterId)
            {
                return NotFound();
            }
        }

        bool includeInternal = hasReadPermission;
        string? userId = User.GetUserId();

        LogFetchingComments(id, userId, tenantContext.TenantId.Value, hasReadPermission, includeInternal);

        IReadOnlyList<InquiryCommentDto> comments = await bus.InvokeAsync<IReadOnlyList<InquiryCommentDto>>(
            new GetInquiryCommentsQuery(InquiryId.Create(id), includeInternal), cancellationToken);

        LogCommentsReturned(id, userId, comments.Count, includeInternal);

        IReadOnlyList<InquiryCommentResponse> response = comments
            .Select(ToInquiryCommentResponse)
            .ToList();

        return Ok(response);
    }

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

    [LoggerMessage(EventName = "inquiry.submitted", Level = LogLevel.Information, Message = "Inquiry submitted")]
    private partial void LogInquiryCreated();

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
