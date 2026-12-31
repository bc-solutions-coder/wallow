using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Notifications.Application.Channels.Email.Interfaces;
using Wallow.Notifications.Application.Preferences.Interfaces;
using Wallow.Notifications.Domain.Preferences;
using Wallow.Notifications.Infrastructure.Services;
using Wallow.Shared.Contracts;
using Wallow.Shared.Contracts.Identity;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Notifications.Infrastructure.Delivery;

/// <summary>The event is only a wake-up. Identity determines the owner and the frozen audience.</summary>
public sealed partial class IdentityMailDelivery(IServiceScopeFactory scopes, IOptionsMonitor<ManagedEmailOptions> options,
    TimeProvider clock) : IIdentityMailDelivery
{
    public async Task ReceiveAsync(IntegrationEvent message, CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopes.CreateAsyncScope();
        IServiceProvider services = scope.ServiceProvider;
        IIdentityMailReader? reader = services.GetService<IIdentityMailReader>();
        if (reader is null)
        {
            return;
        }

        IdentityMailReceipt? receipt = await reader.FindAsync(message.EventId, cancellationToken);
        if (receipt is null || receipt.Event.GetType() != message.GetType() ||
            !IdentityMail.Matches(receipt, message.EventId, receipt.Purpose, clock.GetUtcNow()))
        {
            throw new InvalidOperationException("Unverified or expired Identity mail operation.");
        }

        // The protected issuance receipt pins the transport across retries and configuration changes.
        if (!receipt.Managed)
        {
            await SendLegacyAsync(services, receipt, cancellationToken);
            return;
        }

        if (!options.CurrentValue.IdentityEnabled || !options.CurrentValue.EnqueueEnabled)
        {
            LogPaused(services.GetRequiredService<ILogger<IdentityMailDelivery>>(), receipt.OperationId);
            return;
        }

        if (receipt.TenantId is not { } owner)
        {
            await services.GetRequiredService<PlatformEmailDelivery>().EnqueueAsync(receipt, cancellationToken);
            return;
        }

        TenantId tenant = TenantId.Create(owner);
        using IDisposable binding = services.GetRequiredService<ITenantContextFactory>().CreateScope(tenant);
        ManagedEmail request = IdentityMail.Create(receipt);
        EmailSubmission result = await services.GetRequiredService<IManagedEmailQueue>().EnqueueAsync(request, cancellationToken);
        if (result.Status is not (SubmissionStatus.Recorded or SubmissionStatus.Duplicate or SubmissionStatus.Disabled))
        {
            throw new InvalidOperationException($"Unroutable Identity mail operation ({result.Status}).");
        }
    }

    private async Task SendLegacyAsync(IServiceProvider services, IdentityMailReceipt receipt, CancellationToken ct)
    {
        if (receipt.Recipients.Count == 0)
        {
            return;
        }

        // ReceiveAsync created a private scope. Bind its owner before resolving tenant-aware services.
        using IDisposable? binding = receipt.TenantId is { } owner
            ? services.GetRequiredService<ITenantContextFactory>().CreateScope(TenantId.Create(owner))
            : null;
        if (IdentityMail.Policy(receipt) == EmailPolicy.Preference)
        {
            if (binding is null || receipt.UserId is not { } user || user == Guid.Empty)
            {
                throw new InvalidOperationException("Missing Identity email preference owner.");
            }

            INotificationPreferenceChecker preferences = services.GetRequiredService<INotificationPreferenceChecker>();
            if (!await preferences.IsChannelEnabledAsync(UserId.Create(user), ChannelType.Email, receipt.Purpose, ct))
            {
                return;
            }
        }

        // Previously issued credentials never enter the legacy plaintext retry table.
        RenderedMail content = await services.GetRequiredService<IdentityMailRenderer>().RenderAsync(receipt, ct);
        IEmailProvider provider = services.GetRequiredService<IEmailProvider>();
        ILogger<IdentityMailDelivery> logger = services.GetRequiredService<ILogger<IdentityMailDelivery>>();
        string[] addresses = receipt.Recipients.DistinctBy(address =>
        {
            int at = address.IndexOf('@', StringComparison.Ordinal);
            return at < 0 ? address : address[..at] + address[at..].ToLowerInvariant();
        }, StringComparer.Ordinal).ToArray();
        for (int index = 0; index < addresses.Length; index++)
        {
            string address = addresses[index];
            if (!AppriseEmailAdapter.IsValid(address, content.Subject, content.Body))
            {
                if (addresses.Length == 1)
                {
                    throw new InvalidOperationException("Invalid Identity email.");
                }

                LogLegacyFailure(logger, receipt.OperationId, index);
                continue;
            }

            // SMTP failure can be ambiguous. Never replay a whole fan-out for one failed address
            // or surface provider diagnostics that might contain a credential or recipient.
            try
            {
                if (receipt.ExpiresAt <= clock.GetUtcNow().UtcDateTime ||
                    await services.GetRequiredService<IIdentityMailReader>().FindAsync(receipt.OperationId, ct) is null)
                {
                    LogLegacyFailure(logger, receipt.OperationId, index);
                    continue;
                }

                EmailDeliveryResult result = await provider.SendAsync(new EmailDeliveryRequest(address, null, content.Subject, content.Body), ct);
                if (!result.Success)
                {
                    LogLegacyFailure(logger, receipt.OperationId, index);
                }
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                LogLegacyFailure(logger, receipt.OperationId, index);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Legacy Identity email operation {OperationId} needs review for recipient index {Index}")]
    private static partial void LogLegacyFailure(ILogger logger, Guid operationId, int index);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Managed Identity mail admission paused for {OperationId}")]
    private static partial void LogPaused(ILogger logger, Guid operationId);
}

public sealed class IdentityMailSource(IEnumerable<IIdentityMailReader> readers, IdentityMailRenderer renderer, TimeProvider clock)
{
    internal async Task<bool> AuthorizesAsync(ManagedEmail request, CancellationToken ct)
    {
        IdentityMailReceipt? receipt = await FindAsync(request.SourceId, request.TenantId.Value,
            request.Purpose, request.ExpiresAt, ct);
        if (receipt is null)
        {
            return false;
        }

        ManagedEmail expected = IdentityMail.Create(receipt);
        return expected.Destinations.SequenceEqual(request.Destinations) &&
            expected with { Destinations = request.Destinations } == request;
    }

    private async Task<IdentityMailReceipt?> FindAsync(Guid operationId, Guid? owner, string purpose,
        DateTimeOffset? expiresAt, CancellationToken ct)
    {
        if (readers.SingleOrDefault() is not { } reader)
        {
            return null;
        }
        IdentityMailReceipt? receipt = await reader.FindAsync(operationId, ct);
        if (receipt is not { Managed: true } || receipt.TenantId != owner ||
            !IdentityMail.Matches(receipt, operationId, purpose, clock.GetUtcNow()) ||
            expiresAt is null || expiresAt > receipt.ExpiresAt || expiresAt <= clock.GetUtcNow())
        {
            return null;
        }
        return receipt;
    }

    internal async Task<RenderedMail?> ResolveAsync(Guid operationId, Guid? owner, string purpose,
        EmailDestination destination, EmailPolicy policy, DateTimeOffset? expiresAt, CancellationToken ct)
    {
        IdentityMailReceipt? receipt = await FindAsync(operationId, owner, purpose, expiresAt, ct);
        if (receipt is null || policy != IdentityMail.Policy(receipt) ||
            (policy == EmailPolicy.Preference && receipt.UserId != destination.UserId?.Value) ||
            !receipt.Recipients.Contains(destination.Mailbox, StringComparer.Ordinal))
        {
            return null;
        }
        return await renderer.RenderAsync(receipt, ct);
    }
}
