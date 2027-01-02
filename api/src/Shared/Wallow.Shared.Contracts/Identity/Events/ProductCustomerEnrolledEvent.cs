namespace Wallow.Shared.Contracts.Identity.Events;

/// <summary>Published with the new customer grant. Delivery rechecks it before opening an inbox.</summary>
public sealed record ProductCustomerEnrolledEvent : IntegrationEvent
{
    public required Guid TenantId { get; init; }
    public required Guid ProductId { get; init; }
    public required Guid UserId { get; init; }
}
