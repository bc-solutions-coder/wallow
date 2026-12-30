using System.Diagnostics;
using System.Diagnostics.Metrics;
using Wallow.Shared.Kernel;

namespace Wallow.Inquiries.Application.Telemetry;

public enum InquirySubmissionOutcome { Accepted, Rejected, Cancelled, Failed }

/// <summary>Only authorized submissions reach this operation. HTTP metrics include pre-action rejections.</summary>
public static class InquiryTelemetry
{
    public static readonly ActivitySource ActivitySource = Diagnostics.CreateActivitySource("Inquiries");
    private static readonly Meter _meter = Diagnostics.CreateMeter("Inquiries");
    private static readonly Counter<long> _submissions = _meter.CreateCounter<long>("inquiry.submissions",
        description: "Completed inquiry submission attempts");

    public static void Complete(Activity? activity, InquirySubmissionOutcome outcome)
    {
        string status = outcome switch
        {
            InquirySubmissionOutcome.Accepted => "accepted",
            InquirySubmissionOutcome.Rejected => "rejected",
            InquirySubmissionOutcome.Cancelled => "cancelled",
            _ => "failed",
        };
        if (outcome == InquirySubmissionOutcome.Failed) { activity?.SetStatus(ActivityStatusCode.Error); }
        activity?.SetTag("outcome", status);
        _submissions.Add(1, new KeyValuePair<string, object?>("outcome", status));
    }
}
