using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Inquiries.Api.Contracts;
using Wallow.Inquiries.Application.DTOs;
using Wallow.Inquiries.Application.Queries.GetSubmittedInquiries;
using Wallow.Shared.Api.Extensions;
using Wallow.Shared.Kernel.Results;

namespace Wallow.Inquiries.Api.Controllers;

public partial class InquiriesController
{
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
}
