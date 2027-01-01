using Wallow.Notifications.Application.Channels.Push.Commands.SendPush;
using Wallow.Notifications.Domain.Channels.Push.Entities;
using Wallow.Notifications.Domain.Channels.Push.Enums;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.Results;

namespace Wallow.Notifications.Application.Channels.Push.Interfaces;

public interface IManagedPushQueue
{
    bool Enabled { get; }
    Task<Result> EnqueueAsync(SendPushCommand command, CancellationToken cancellationToken);
}

public interface IPushProfileCatalog
{
    PushProfile? Resolve(TenantId tenant, PushPlatform platform, string name, string revision);
    bool IsCurrent(TenantPushConfiguration configuration);
    bool IsValidAppleCredential(string credentials);
}
