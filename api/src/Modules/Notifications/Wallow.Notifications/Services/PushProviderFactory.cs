using Microsoft.Extensions.Logging;
using Wallow.Notifications.Application.Channels.Push.Interfaces;
using Wallow.Notifications.Domain.Channels.Push;
using Wallow.Notifications.Domain.Channels.Push.Enums;

namespace Wallow.Notifications.Infrastructure.Services;

public sealed class PushProviderFactory(
    ITenantPushConfigurationRepository configurationRepository,
    IPushCredentialEncryptor credentialEncryptor,
    IHttpClientFactory httpClientFactory,
    ILoggerFactory loggerFactory) : IPushProviderFactory
{
    public async Task<IPushProvider> GetProviderAsync(DeviceRegistration device)
    {
        PushPlatform platform = device.Platform;
        Domain.Channels.Push.Entities.TenantPushConfiguration? config = await configurationRepository
            .GetByPlatformAsync(platform);

        if (config is not null && (config.Profile is not null || config.TenantId != device.TenantId || config.Platform != platform))
        {
            // A legacy job cannot use or fall back from a managed revision.
            return new UnavailableWebPushProvider();
        }
        if (config is { IsEnabled: true })
        {
            string credentials = credentialEncryptor.Decrypt(config.EncryptedCredentials);
            HttpClient httpClient = httpClientFactory.CreateClient($"Push_{platform}");

            return platform switch
            {
                PushPlatform.Fcm => new FcmPushProvider(httpClient, credentials, loggerFactory.CreateLogger<FcmPushProvider>()),
                PushPlatform.Apns => new ApnsPushProvider(httpClient, credentials, loggerFactory.CreateLogger<ApnsPushProvider>(), device.RegisteredAt),
                PushPlatform.WebPush => new WebPushPushProvider(httpClient, credentials, device),
                _ => new LogPushProvider(loggerFactory.CreateLogger<LogPushProvider>())
            };
        }

        return platform == PushPlatform.WebPush ? new UnavailableWebPushProvider() : new LogPushProvider(loggerFactory.CreateLogger<LogPushProvider>());
    }
}
