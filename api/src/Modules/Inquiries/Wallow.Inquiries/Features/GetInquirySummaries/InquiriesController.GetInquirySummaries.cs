using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Inquiries.Api.Contracts;
using Wallow.Inquiries.Application.DTOs;
using Wallow.Inquiries.Application.Queries.GetInquirySummaries;
using Wallow.Shared.Kernel.Identity.Authorization;

namespace Wallow.Inquiries.Api.Controllers;

public partial class InquiriesController
{
    /// <summary>
    /// List inquiry summaries in the current tenant.
    /// </summary>
    /// <remarks>
    /// Requires InquiriesRead in the active tenant.
    /// Newest first. Use limit=25 (default) or up to 100 items. Repeat the same status filter
    /// with nextCursor within 15 minutes. Restart from page one if the cursor expires.
    /// </remarks>
    [HttpGet("summaries")]
    [HasPermission(PermissionType.InquiriesRead)]
    [ProducesResponseType(typeof(InquirySummaryPage), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> GetSummaries(
        [FromServices] IDataProtectionProvider protection,
        [FromQuery, Range(1, 100)] int limit = 25,
        [FromQuery] string? cursor = null,
        [FromQuery] string? status = null,
        CancellationToken ct = default)
    {
        if (!TryGetPage(protection, "summaries", status, limit, cursor, out InquiryPageRequest page, out InquiryCursor continuation))
        {
            return ValidationProblem(ModelState);
        }

        InquiryWindow window = await bus.InvokeAsync<InquiryWindow>(
            new GetInquirySummariesQuery(page), ct);
        return Ok(continuation.ToPage(window));
    }
}
