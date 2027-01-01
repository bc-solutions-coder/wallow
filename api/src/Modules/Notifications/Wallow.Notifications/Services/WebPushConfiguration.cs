using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text.Json;
using Wallow.Notifications.Application.Channels.Push.Interfaces;
using Wallow.Notifications.Domain.Channels.Push;
using Wallow.Notifications.Domain.Channels.Push.Entities;
using Wallow.Notifications.Domain.Channels.Push.Enums;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Notifications.Infrastructure.Services;

public sealed class WebPushConfiguration(
    ITenantPushConfigurationRepository repository,
    IPushCredentialEncryptor encryptor,
    TimeProvider timeProvider,
    ITenantContext tenantContext) : IWebPushConfiguration
{
    public async Task<WebPushPublicKey?> RotateAsync(string subject, CancellationToken cancellationToken)
    {
        TenantPushConfiguration? configuration = await repository.GetByPlatformAsync(PushPlatform.WebPush, cancellationToken);
        WebPushCredentials? previous = configuration is null ? null : ReadCredentials(configuration.EncryptedCredentials);
        if (configuration is not null && previous is null) { return null; }
        using ECDsa signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        ECParameters parameters = signer.ExportParameters(true);
        WebPushSigningKey key = new(Guid.NewGuid().ToString("N"),
            Base64Url.EncodeToString([4, .. parameters.Q.X!, .. parameters.Q.Y!]), Base64Url.EncodeToString(parameters.D!), false);
        WebPushCredentials next = new(subject, key.Id, [.. previous?.Keys ?? [], key]);
        if (!next.IsValidReplacementFor(previous)) { return null; }
        string encrypted = encryptor.Encrypt(JsonSerializer.Serialize(next, JsonSerializerOptions.Web));
        if (configuration is null)
        {
            configuration = TenantPushConfiguration.Create(TenantScope.Require(tenantContext.TenantId), PushPlatform.WebPush, encrypted, timeProvider);
        }
        else { configuration.UpdateCredentials(encrypted, timeProvider); }
        await repository.UpsertAsync(configuration, cancellationToken);
        return new WebPushPublicKey(key.Id, key.PublicKey);
    }

    public async Task<bool> RetireAsync(string keyId, CancellationToken cancellationToken)
    {
        TenantPushConfiguration? configuration = await repository.GetByPlatformAsync(PushPlatform.WebPush, cancellationToken);
        WebPushCredentials? previous = configuration is null ? null : ReadCredentials(configuration.EncryptedCredentials);
        if (configuration is null || previous is null ||
            previous.Retire(keyId) is not { } next)
        {
            return false;
        }

        configuration.UpdateCredentials(encryptor.Encrypt(JsonSerializer.Serialize(next, JsonSerializerOptions.Web)), timeProvider);
        await repository.UpsertAsync(configuration, cancellationToken);
        return true;
    }

    public async Task<IReadOnlyList<WebPushKeyVersion>> GetVersionsAsync(CancellationToken cancellationToken)
    {
        TenantPushConfiguration? configuration = await repository.GetByPlatformAsync(PushPlatform.WebPush, cancellationToken);
        WebPushCredentials? credentials = configuration is null ? null : ReadCredentials(configuration.EncryptedCredentials);
        return credentials?.Keys.Select(key => new WebPushKeyVersion(key.Id, key.PublicKey, key.Retired, key.Id == credentials.CurrentKeyId)).ToArray() ?? [];
    }

    public async Task<bool> IsAvailableAsync(string? keyId, CancellationToken cancellationToken)
    {
        WebPushCredentials? credentials = await GetCredentialsAsync(cancellationToken);
        return credentials?.IsAvailable(keyId) == true;
    }

    public async Task<WebPushPublicKey?> GetCurrentKeyAsync(CancellationToken cancellationToken)
    {
        WebPushCredentials? credentials = await GetCredentialsAsync(cancellationToken);
        WebPushSigningKey? key = credentials?.Keys.SingleOrDefault(key => key.Id == credentials.CurrentKeyId && !key.Retired);
        return key is null ? null : new WebPushPublicKey(key.Id, key.PublicKey);
    }

    public async Task<bool> CanRegisterAsync(WebPushSubscription subscription, string keyId, bool existingSubscription, CancellationToken cancellationToken)
    {
        if (!WebPushProtocol.IsValidSubscription(subscription, timeProvider.GetUtcNow()))
        {
            return false;
        }
        WebPushCredentials? credentials = await GetCredentialsAsync(cancellationToken);
        return credentials?.CanRegister(keyId, existingSubscription) == true;
    }

    public Task<bool> ValidateReplacementAsync(string credentials, string? previousCredentials, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        WebPushCredentials? next = WebPushCredentials.Parse(credentials);
        WebPushCredentials? previous = previousCredentials is null ? null : ReadCredentials(previousCredentials);
        return Task.FromResult((previousCredentials is null || previous is not null) && next is not null && next.IsValidReplacementFor(previous));
    }

    public async Task<WebPushCredentials?> GetCredentialsAsync(CancellationToken cancellationToken)
    {
        TenantPushConfiguration? configuration = await repository.GetByPlatformAsync(PushPlatform.WebPush, cancellationToken);
        return configuration is { IsEnabled: true } ? ReadCredentials(configuration.EncryptedCredentials) : null;
    }

    private WebPushCredentials? ReadCredentials(string encryptedCredentials)
    {
        try
        {
            WebPushCredentials? credentials = WebPushCredentials.Parse(encryptor.Decrypt(encryptedCredentials));
            return credentials is not null && credentials.IsValidReplacementFor(null) ? credentials : null;
        }
        catch (Exception exception) when (exception is CryptographicException or FormatException)
        {
            return null;
        }
    }
}
