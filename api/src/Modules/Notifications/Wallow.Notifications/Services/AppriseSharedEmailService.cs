using Microsoft.Extensions.Options;
using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Notifications.Domain.Delivery;
using Wallow.Notifications.Infrastructure.Delivery;
using Wallow.Shared.Contracts.Notifications.Email;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Notifications.Infrastructure.Services;

/// <summary>Immediate, single-attempt submission for callers without a durable operation ID.</summary>
public sealed class AppriseSharedEmailService(
    ITenantContext tenant, IOptionsMonitor<ManagedEmailOptions> options,
    EmailRoutes routes, AppriseEmailAdapter adapter) : IEmailService
{
    public async Task SendAsync(string to, string? from, string subject, string body,
        CancellationToken cancellationToken = default)
    {
        EmailRoute route = Resolve(from, cancellationToken);
        EnsureAccepted(await NotificationMetrics.SubmitAsync("shared-email", route.Fingerprint(), () =>
            adapter.SendAsync(route, to, subject, body, cancellationToken)));
    }

    public async Task SendWithAttachmentAsync(string to, string? from, string subject, string body,
        byte[] attachment, string attachmentName, string attachmentContentType = "application/octet-stream",
        CancellationToken cancellationToken = default)
    {
        EmailRoute route = Resolve(from, cancellationToken);
        EnsureAccepted(await NotificationMetrics.SubmitAsync("shared-email", route.Fingerprint(), () =>
            adapter.SendWithAttachmentAsync(route, to, subject, body, attachment,
                attachmentName, attachmentContentType, cancellationToken)));
    }

    private EmailRoute Resolve(string? from, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ManagedEmailOptions settings = options.CurrentValue;
        if (!settings.SharedEnabled || !settings.DispatchEnabled || !tenant.IsResolved ||
            from is not null && !AppriseEmailAdapter.IsMailbox(from))
        {
            throw new EmailSubmissionException(acceptanceUnknown: false);
        }

        // The selected saved service fixes the SMTP sender. Never template From.
        return routes.Resolve(tenant.TenantId, "SharedEmail", from ?? "default", EmailPolicy.Required, null)
            ?? throw new EmailSubmissionException(acceptanceUnknown: false);
    }

    private static void EnsureAccepted(TransportResult result)
    {
        if (result.Status != DeliveryStatus.Accepted)
        {
            throw new EmailSubmissionException(result.Status == DeliveryStatus.Unknown);
        }
    }
}
