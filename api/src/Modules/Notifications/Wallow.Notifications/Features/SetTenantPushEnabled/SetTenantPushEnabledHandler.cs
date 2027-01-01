using Wallow.Notifications.Application.Channels.Push.Interfaces;
using Wallow.Notifications.Domain.Channels.Push.Entities;
using Wallow.Notifications.Domain.Errors;
using Wallow.Shared.Kernel.Errors;
using Wallow.Shared.Kernel.Results;

namespace Wallow.Notifications.Application.Channels.Push.Commands.SetTenantPushEnabled;

public sealed class SetTenantPushEnabledHandler(
    ITenantPushConfigurationRepository configurationRepository,
    TimeProvider timeProvider,
    IPushProfileCatalog profiles)
{
    public async Task<Result> Handle(
        SetTenantPushEnabledCommand command,
        CancellationToken cancellationToken)
    {
        TenantPushConfiguration? configuration = await configurationRepository.GetByPlatformAsync(
            command.Platform,
            cancellationToken);

        if (configuration is null)
        {
            return Result.Failure(NotificationsErrors.TenantPushConfigurationNotFound);
        }

        if (command.IsEnabled)
        {
            if (configuration.Profile is not null && !profiles.IsCurrent(configuration))
            {
                return Result.Failure(SharedErrors.ValidationFailed);
            }
            configuration.Enable(timeProvider);
        }
        else
        {
            configuration.Disable(timeProvider);
        }

        await configurationRepository.UpsertAsync(configuration, cancellationToken);

        return Result.Success();
    }
}
