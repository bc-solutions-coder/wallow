using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Wallow.Shared.Contracts.Realtime;
using Wallow.Shared.Kernel.Identity;

namespace Wallow.Api.Tests.Integration.NotificationJourney;

internal sealed class StatusObservers(JourneyHost host, TenantId tenant, TenantId other) : IDisposable
{
    private readonly HttpClient _reader = host.As(tenant, "inquiries.read");
    private readonly HttpClient _denied = host.As(tenant, "profile");
    private readonly HttpClient _foreign = host.As(other, "inquiries.read inquiries.write");
    private readonly List<StreamReader> _streams = [];

    public HttpClient Reader => _reader;
    public HttpClient Foreign => _foreign;

    public async Task OpenAsync(CancellationToken ct)
    {
        foreach (HttpClient client in new[] { _reader, _denied, _foreign })
        {
            _streams.Add(new StreamReader(await client.GetStreamAsync("/events?subscribe=Inquiries", ct)));
        }

        // A marker sent through Valkey proves all three connections have subscribed.
        await VerifyIsolationAsync(ct);
    }

    public async Task ExpectAsync(Guid id, string status, CancellationToken ct)
    {
        JsonElement update = await NextAsync(_streams[0], ct);
        update.GetProperty("Type").GetString().Should().Be("InquiryStatusUpdated");
        JsonElement payload = update.GetProperty("Payload");
        payload.GetProperty("InquiryId").GetGuid().Should().Be(id);
        payload.GetProperty("NewStatus").GetString().Should().Be(status);
        payload.EnumerateObject().Should().HaveCount(2);
        await VerifyIsolationAsync(ct);
    }

    public async Task ExpectInquiryAsync(Guid id, string type, CancellationToken ct)
    {
        JsonElement update = await NextAsync(_streams[0], ct);
        update.GetProperty("Type").GetString().Should().Be(type);
        update.GetProperty("Payload").GetProperty("InquiryId").GetGuid().Should().Be(id);
        await VerifyIsolationAsync(ct);
    }

    public async Task VerifyIsolationAsync(CancellationToken ct)
    {
        ISseDispatcher dispatcher = host.Services.GetRequiredService<ISseDispatcher>();
        string marker = Guid.NewGuid().ToString();
        RealtimeEnvelope boundary = RealtimeEnvelope.Create("Inquiries", marker, new { });
        await dispatcher.SendToTenantAsync(tenant.Value, boundary, ct);
        await dispatcher.SendToTenantAsync(other.Value, boundary, ct);
        foreach (StreamReader stream in _streams)
        {
            // Any unexpected status frame before this marker fails the test.
            (await NextAsync(stream, ct)).GetProperty("Type").GetString().Should().Be(marker);
        }
    }

    internal static async Task<JsonElement> NextAsync(StreamReader stream, CancellationToken ct)
    {
        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        while (await stream.ReadLineAsync(deadline.Token) is { } line)
        {
            if (line.StartsWith("data: ", StringComparison.Ordinal))
            {
                return JsonSerializer.Deserialize<JsonElement>(line[6..]);
            }
        }
        throw new EndOfStreamException("Inquiry stream closed prematurely.");
    }

    public void Dispose()
    {
        foreach (StreamReader stream in _streams)
        {
            stream.Dispose();
        }
        _reader.Dispose();
        _denied.Dispose();
        _foreign.Dispose();
    }
}
