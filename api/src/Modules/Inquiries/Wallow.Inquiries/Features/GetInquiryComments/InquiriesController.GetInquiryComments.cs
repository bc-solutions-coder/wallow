using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Inquiries.Api.Contracts;
using Wallow.Inquiries.Application.DTOs;
using Wallow.Inquiries.Application.Queries.GetInquiryById;
using Wallow.Inquiries.Application.Queries.GetInquiryComments;
using Wallow.Inquiries.Domain.Identity;
using Wallow.Shared.Kernel.Extensions;
using Wallow.Shared.Kernel.Identity.Authorization;
using Wallow.Shared.Kernel.Results;

namespace Wallow.Inquiries.Api.Controllers;

public partial class InquiriesController
{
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
}
