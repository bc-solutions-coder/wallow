using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Inquiries.Api.Contracts;
using Wallow.Inquiries.Application.DTOs;
using Wallow.Inquiries.Application.Queries.GetSubmittedInquirySummaries;

namespace Wallow.Inquiries.Api.Controllers;

public partial class InquiriesController
{
    /// <summary>
    /// List summaries of inquiries submitted by the current user.
    /// </summary>
    /// <remarks>
    /// Uses the signed-in submitter. Service accounts and missing user IDs return an empty page.
    /// Newest first. Use limit=25 (default) or up to 100 items. Repeat the same status filter
    /// with nextCursor within 15 minutes. Restart from page one if the cursor expires.
    /// </remarks>
    [HttpGet("submitted/summaries")]
    [ProducesResponseType(typeof(InquirySummaryPage), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> GetSubmittedSummaries(
        [FromServices] IDataProtectionProvider protection,
        [FromQuery, Range(1, 100)] int limit = 25,
        [FromQuery] string? cursor = null,
        [FromQuery] string? status = null,
        CancellationToken ct = default)
    {
        string? submitterId = ExtractSubmitterId();
        if (submitterId is null)
        {
            return Ok(new InquirySummaryPage([], null));
        }

        if (!TryGetPage(protection, "submitted/summaries", status, limit, cursor, out InquiryPageRequest page, out InquiryCursor continuation))
        {
            return ValidationProblem(ModelState);
        }

        InquiryWindow window = await bus.InvokeAsync<InquiryWindow>(
            new GetSubmittedInquirySummariesQuery(page, submitterId), ct);
        return Ok(continuation.ToPage(window));
    }
}
