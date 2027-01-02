namespace Wallow.Shared.Contracts.Identity;

/// <summary>Live Identity directory. Management endpoints must authenticate the management audience before using an actor ID.</summary>
public interface IProductAdministration
{
    Task<bool> CanManageAsync(Guid tenantId, Guid? productId, Guid actorId, CancellationToken ct);
    Task<Guid?> FindApplicationAsync(Guid tenantId, Guid productId, string clientId, Guid actorId, CancellationToken ct);
    Task<VerifiedApplication?> ResolveApplicationAsync(string clientId, CancellationToken ct);
}

public sealed record VerifiedApplication(Guid TenantId, Guid ProductId, Guid RegistrationId, string ClientId);
