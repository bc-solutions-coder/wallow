using Wallow.Shared.Contracts.Branding;

namespace Wallow.Api;

internal sealed class DisabledClientBrandingProvider : IClientBrandingProvider
{
    public Task<PublicClientBranding?> FindAsync(string clientId, CancellationToken ct = default) =>
        Task.FromResult<PublicClientBranding?>(null);

    public Task<string?> FindCurrentDisplayNameAsync(string clientId, CancellationToken ct = default) =>
        Task.FromResult<string?>(null);
}
