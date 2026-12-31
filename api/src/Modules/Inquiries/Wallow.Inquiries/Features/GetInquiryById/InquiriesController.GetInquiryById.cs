using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Inquiries.Api.Contracts;
using Wallow.Inquiries.Application.DTOs;
using Wallow.Inquiries.Application.Queries.GetInquiryById;
using Wallow.Shared.Api.Extensions;
using Wallow.Shared.Kernel.Extensions;
using Wallow.Shared.Kernel.Identity.Authorization;
using Wallow.Shared.Kernel.Results;

namespace Wallow.Inquiries.Api.Controllers;

public partial class InquiriesController
{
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
}
