using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Wallow.Branding.Application;
using Wallow.Branding.Application.DTOs;
using Wallow.Branding.Application.Interfaces;
using Wallow.Branding.Domain.Entities;

namespace Wallow.Branding.Infrastructure.Services;

public sealed class ClientBrandingService(
    IClientBrandingRepository repository,
    ClientLogoStorage logos,
    [FromKeyedServices("BrandingCache")] IMemoryCache cache) : IClientBrandingService
{
    private sealed record SignedLogo(string Key, string Url);

    public async Task<ClientBrandingDto?> GetBrandingAsync(string clientId, CancellationToken ct = default)
    {
        // Another instance may already have displaced and removed our cached key.
        ClientBranding? entity = await repository.FindCurrentAsync(clientId, ct);
        if (entity is null)
        {
            return null;
        }

        string? logoUrl = null;
        if (logos.Available && !string.IsNullOrEmpty(entity.LogoStorageKey))
        {
            string cacheKey = $"client-branding:{clientId}";
            if (cache.TryGetValue(cacheKey, out SignedLogo? cached) && cached?.Key == entity.LogoStorageKey)
            {
                logoUrl = cached.Url;
            }
            else
            {
                logoUrl = await logos.SignAsync(entity.LogoStorageKey, ct);
                if (logoUrl is not null)
                {
                    // Hot clients must not extend a one-hour signature past its expiry.
                    cache.Set(cacheKey, new SignedLogo(entity.LogoStorageKey, logoUrl), new MemoryCacheEntryOptions
                    {
                        AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(5),
                        Size = 1
                    });
                }
            }
        }

        return new ClientBrandingDto(entity.ClientId, entity.DisplayName, entity.Tagline, logoUrl, entity.ThemeJson);
    }

    public void InvalidateCache(string clientId) => cache.Remove($"client-branding:{clientId}");
}
