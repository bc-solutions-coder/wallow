using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Inquiries.Api.Contracts;
using Wallow.Inquiries.Application.Commands.AddInquiryComment;
using Wallow.Inquiries.Domain.Identity;
using Wallow.Shared.Api.Extensions;
using Wallow.Shared.Kernel.Extensions;
using Wallow.Shared.Kernel.Identity.Authorization;
using Wallow.Shared.Kernel.Results;

namespace Wallow.Inquiries.Api.Controllers;

public partial class InquiriesController
{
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
}
