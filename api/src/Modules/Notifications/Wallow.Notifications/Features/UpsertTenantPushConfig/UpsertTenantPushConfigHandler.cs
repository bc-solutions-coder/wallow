using Wallow.Notifications.Domain.Channels.Push.Enums;
using Wallow.Notifications.Domain.Errors;
using Wallow.Notifications.Application.Channels.Push.Interfaces;
using Wallow.Notifications.Domain.Channels.Push.Entities;
using Wallow.Shared.Kernel.Errors;
using Wallow.Shared.Kernel.Results;

namespace Wallow.Notifications.Application.Channels.Push.Commands.UpsertTenantPushConfig;

public sealed class UpsertTenantPushConfigHandler(
    ITenantPushConfigurationRepository configurationRepository,
    IPushCredentialEncryptor credentialEncryptor,
    TimeProvider timeProvider,
    IWebPushConfiguration webPushConfiguration,
    IPushProfileCatalog profiles)
{
    public async Task<Result> Handle(
        UpsertTenantPushConfigCommand command,
        CancellationToken cancellationToken)
    {
        TenantPushConfiguration? existing = await configurationRepository.GetByPlatformAsync(
            command.Platform,
            cancellationToken);

        if (command.RawCredentials.TrimStart().StartsWith("apprise:", StringComparison.OrdinalIgnoreCase))
        {
            if (command.RawCredentials.Split(':') is not ["apprise", var name, var revision] ||
                profiles.Resolve(command.TenantId, command.Platform, name, revision) is not { } profile ||
                (existing?.Profile == name && existing?.ProfileRevision == revision && existing?.ProfileFingerprint != profile.Fingerprint))
            {
                return Result.Failure(SharedErrors.ValidationFailed);
            }
            existing ??= TenantPushConfiguration.CreateManaged(command.TenantId, command.Platform, profile, timeProvider);
            existing.SelectProfile(profile, timeProvider);
            await configurationRepository.UpsertAsync(existing, cancellationToken);
            return Result.Success();
        }
        if (command.Platform == PushPlatform.Apns && !profiles.IsValidAppleCredential(command.RawCredentials))
        {
            return Result.Failure(SharedErrors.ValidationFailed);
        }

        if (command.Platform == PushPlatform.WebPush
            && !await webPushConfiguration.ValidateReplacementAsync(command.RawCredentials, existing?.EncryptedCredentials, cancellationToken))
        {
            return Result.Failure(NotificationsErrors.WebPushInvalidConfiguration);
        }

        string encryptedCredentials = credentialEncryptor.Encrypt(command.RawCredentials);
        if (existing is not null)
        {
            existing.UpdateCredentials(encryptedCredentials, timeProvider);
        }
        else
        {
            TenantPushConfiguration configuration = TenantPushConfiguration.Create(
                command.TenantId,
                command.Platform,
                encryptedCredentials,
                timeProvider);

            existing = configuration;
        }

        await configurationRepository.UpsertAsync(existing, cancellationToken);

        return Result.Success();
    }
}
