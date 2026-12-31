// ReSharper disable UnusedAutoPropertyAccessor.Global
namespace Wallow.Shared.Contracts.Identity.Events;

/// <summary>
/// Published when a new organization is created.
/// Consumers: Notifications (welcome email to the creator)
/// </summary>
public sealed record OrganizationCreatedEvent : IntegrationEvent
{
    public required Guid OrganizationId { get; init; }
    public required Guid TenantId { get; init; }
    public required string Name { get; init; }
    public string? Domain { get; init; }
    public required string CreatorEmail { get; init; }
    public Guid? CreatorUserId { get; init; }
}
