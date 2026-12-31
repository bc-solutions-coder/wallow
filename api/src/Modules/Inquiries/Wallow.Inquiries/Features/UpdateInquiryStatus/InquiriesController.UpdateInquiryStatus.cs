using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Inquiries.Api.Contracts;
using Wallow.Inquiries.Application.Commands.UpdateInquiryStatus;
using Wallow.Inquiries.Application.DTOs;
using Wallow.Inquiries.Domain.Enums;
using Wallow.Shared.Api.Extensions;
using Wallow.Shared.Kernel.Identity.Authorization;
using Wallow.Shared.Kernel.Results;

namespace Wallow.Inquiries.Api.Controllers;

public partial class InquiriesController
{
    /// <summary>
    /// Advance an inquiry's status.
    /// </summary>
    /// <remarks>
    /// Requires InquiriesWrite in the current tenant and returns the updated inquiry. Status names are
    /// case-insensitive, and only New to Reviewed, Reviewed to Contacted, and Contacted to Closed transitions
    /// are allowed. An unknown inquiry returns 404. If another writer changes the status or links the
    /// submitter during the update, the API returns 409. Reload the inquiry before retrying.
    /// Repeated, backward and skipped transitions return 422.
    /// </remarks>
    [HttpPatch("{id:guid}/status")]
    [HasPermission(PermissionType.InquiriesWrite)]
    [ProducesResponseType(typeof(InquiryResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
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
}
