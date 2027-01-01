using System.Collections.ObjectModel;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Wallow.Notifications.Domain.Channels.Sms.ValueObjects;
using Wallow.Notifications.Domain.Delivery;
using Wallow.Shared.Kernel.Identity;

namespace Wallow.Notifications.Infrastructure.Delivery;

public sealed class ManagedSmsOptions
{
    public bool EnqueueEnabled { get; set; }
    public bool DispatchEnabled { get; set; }
    public Collection<SmsRoute> Routes { get; set; } = [];
}

public sealed class SmsRoute : AppriseRoute
{
    public string From { get; set; } = "";
    public int MaxSegments { get; set; }
    public int DailySegmentLimit { get; set; }
    public bool RequireProviderReceipt { get; set; }

    internal string Fingerprint() => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
    {
        TenantId,
        Revision,
        Origin,
        ConfigurationKey,
        Tag,
        Username,
        From,
        MaxSegments,
        DailySegmentLimit,
        RejectsBeforeSendOn429,
        RequireProviderReceipt
    })));
}

internal sealed class AppriseSmsAdapter(AppriseClient client, IOptionsMonitor<ManagedSmsOptions> options,
    IHostEnvironment environment)
{
    // Apprise 2.5 can silently fall back to the sender for unsupported inputs.
    // Do not trim, normalize Unicode digits, or let the gateway parse a list.
    internal static bool IsNumber(string? phone) =>
        phone is { Length: >= 11 and <= 15 } && phone[0] == '+' && phone[1] != '0' &&
        !phone.AsSpan(1).ContainsAnyExceptInRange('0', '9');

    internal SmsRoute? Resolve(TenantId tenant)
    {
        if (tenant == default || tenant == TenantId.Platform || options.CurrentValue.Routes is not { } routes)
        {
            return null;
        }
        SmsRoute[] matches = routes.Where(r => r != null && r.TenantId == tenant.Value).Take(2).ToArray();
        if (matches.Length != 1)
        {
            return null;
        }
        SmsRoute route = matches[0];
        return route.IsValidEndpoint(environment) && Valid(route) ? route : null;
    }

    internal static bool Valid(SmsRoute route) => route.Tag == "sms" && !route.RequireProviderReceipt &&
            IsNumber(route.From) && route.From.Length >= 12 && route.MaxSegments > 0 && route.DailySegmentLimit > 0;

    internal Task<TransportResult> SendAsync(TenantId tenant, string revision, string phone, string body, CancellationToken ct)
    {
        SmsRoute? route = Resolve(tenant);
        if (route is null || revision != route.Fingerprint())
        {
            return Task.FromResult(new TransportResult(DeliveryStatus.Blocked, "route-mismatch"));
        }
        if (!route.Enabled)
        {
            return Task.FromResult(new TransportResult(DeliveryStatus.Suppressed, "route-disabled"));
        }
        int segments = SmsContent.Segments(body);
        if (!IsNumber(phone) || phone == route.From || segments == 0)
        {
            return Task.FromResult(new TransportResult(DeliveryStatus.Failed, "invalid-sms"));
        }
        if (segments > route.MaxSegments || segments > route.DailySegmentLimit)
        {
            return Task.FromResult(new TransportResult(DeliveryStatus.Suppressed, "segment-limit"));
        }

        // Only the enrolled gateway profile selects the sender. A title would alter the body.
        return client.NotifyAsync(route, new { tag = route.Tag, template = new { phone }, body, format = "text" }, ct);
    }
}
