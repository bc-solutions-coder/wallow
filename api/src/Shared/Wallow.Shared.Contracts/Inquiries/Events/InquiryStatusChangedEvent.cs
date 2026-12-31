namespace Wallow.Shared.Contracts.Inquiries.Events;

public sealed record InquiryStatusChangedEvent : IntegrationEvent
{
    // EventId is the durable transition ID. Legacy envelopes lack an owning tenant.
    public Guid TenantId { get; init; }
    public string? SubmitterId { get; init; }
    public required Guid InquiryId { get; init; }
    public required string OldStatus { get; init; }
    public required string NewStatus { get; init; }
    public required DateTime ChangedAt { get; init; }
    public required string SubmitterEmail { get; init; }
}
