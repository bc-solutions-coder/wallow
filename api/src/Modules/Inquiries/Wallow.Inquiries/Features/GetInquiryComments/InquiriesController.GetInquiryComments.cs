using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Inquiries.Api.Contracts;
using Wallow.Inquiries.Application.DTOs;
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

        string? submitterId = hasReadPermission ? null : ExtractSubmitterId();
        if (!hasReadPermission && submitterId is null)
        {
            return NotFound();
        }

        string? userId = User.GetUserId();
        LogFetchingComments(id, userId, tenantContext.TenantId.Value, hasReadPermission, hasReadPermission);
        Result<IReadOnlyList<InquiryCommentDto>> result = await bus.InvokeAsync<Result<IReadOnlyList<InquiryCommentDto>>>(
            new GetInquiryCommentsQuery(InquiryId.Create(id), hasReadPermission, submitterId), cancellationToken);
        if (result.IsFailure)
        {
            return NotFound();
        }

        LogCommentsReturned(id, userId, result.Value.Count, hasReadPermission);
        return Ok(result.Value.Select(ToInquiryCommentResponse).ToList());
    }
}
