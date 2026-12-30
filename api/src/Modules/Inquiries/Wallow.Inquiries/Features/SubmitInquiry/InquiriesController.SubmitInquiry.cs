using System.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Inquiries.Api.Contracts;
using Wallow.Inquiries.Application.Commands.SubmitInquiry;
using Wallow.Inquiries.Application.DTOs;
using Wallow.Inquiries.Application.Telemetry;
using Wallow.Shared.Api.Extensions;
using Wallow.Shared.Kernel.Identity.Authorization;
using Wallow.Shared.Kernel.Results;

namespace Wallow.Inquiries.Api.Controllers;

public partial class InquiriesController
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
}
