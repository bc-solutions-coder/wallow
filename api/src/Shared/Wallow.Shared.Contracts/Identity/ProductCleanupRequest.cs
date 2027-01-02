namespace Wallow.Shared.Contracts.Identity;

public sealed record ProductCleanupRequest(Guid TenantId, Guid ProductId, Guid DeletionId);
