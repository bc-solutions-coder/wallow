using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;
using Wallow.Api.Services;
using Wallow.Inquiries.Api.Contracts;
using Wallow.Shared.Contracts.Realtime;
using Wallow.Shared.Kernel.Identity.Authorization;

namespace Wallow.Api.Tests.Integration.Inquiries;

public sealed partial class InquiryHttpTests
{
    [Fact]
    [Trait("Category", "CrossTenant")]
    public async Task PublicReplyAndPreviewStayInTheSubmittersTenantAcrossReconnect()
    {
        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        deadline.CancelAfter(TimeSpan.FromMinutes(2));
        CancellationToken ct = deadline.Token;
        Guid tenant = Guid.NewGuid();
        Guid otherTenant = Guid.NewGuid();
        Guid user = Guid.NewGuid();
        using HttpClient owner = Client(tenant, user, "user");
        using HttpClient staff = Client(tenant, Guid.NewGuid(), "admin");
        using HttpClient foreign = Client(otherTenant, user, "user");
        using HttpClient other = Client(tenant, Guid.NewGuid(), "user");
        Guid inquiry = await SubmitAsync(owner, user, ct);

        using StreamReader otherOrganization = await Subscribe(foreign, ct);
        using StreamReader otherUser = await Subscribe(other, ct);
        using StreamReader unsubscribed = await Subscribe(owner, ct, "Probe");
        using StreamReader original = await Subscribe(owner, ct);
        await CheckReply(original, unsubscribed, "First reply");

        SseConnectionManager manager = factory.Services.GetRequiredService<SseConnectionManager>();
        manager.CloseConnectionsForUser(user.ToString(), tenant);
        (await original.ReadToEndAsync(ct)).Should().BeEmpty();
        (await unsubscribed.ReadToEndAsync(ct)).Should().BeEmpty();

        using StreamReader reconnected = await Subscribe(owner, ct);
        using StreamReader noSubscription = await Subscribe(owner, ct, "Probe");
        await CheckReply(reconnected, noSubscription, "Second reply");

        async Task CheckReply(StreamReader recipient, StreamReader excluded, string content)
        {
            // Observe the wire independently of the host's subscriber and SSE endpoints.
            RedisChannel channel = new($"sse:tenant:{tenant}", RedisChannel.PatternMode.Literal);
            ChannelMessageQueue published = await factory.Services.GetRequiredService<IConnectionMultiplexer>()
                .GetSubscriber().SubscribeAsync(channel);
            try
            {
                using HttpResponseMessage response = await staff.PostAsJsonAsync($"{Root}/{inquiry}/comments",
                    new AddInquiryCommentRequest(content, false), ct);
                response.StatusCode.Should().Be(System.Net.HttpStatusCode.Created);
                RealtimeEnvelope[] delivered = [await NextEvent(recipient, ct), await NextEvent(recipient, ct)];
                RealtimeEnvelope reply = delivered.Single(e => e.Type == "InquiryCommentAdded");
                JsonElement payload = (JsonElement)reply.Payload;
                payload.GetProperty("CommentContent").GetString().Should().Be(content);
                payload.GetProperty("InquiryId").GetGuid().Should().Be(inquiry);
                payload.GetProperty("TenantId").GetGuid().Should().Be(tenant);
                RealtimeEnvelope preview = delivered.Single(e => e.Type == "NotificationCreated");
                preview.RequiredPermission.Should().Be(PermissionType.NotificationRead);
                ((JsonElement)preview.Payload).GetProperty("Message").GetString().Should().Be(content);

                // A later marker proves the excluded connections are live without a negative timeout.
                await Probe(tenant, ct);
                await Probe(otherTenant, ct);
                (await NextEvent(otherOrganization, ct)).Type.Should().Be("Probe");
                (await NextEvent(otherUser, ct)).Type.Should().Be("Probe");
                (await NextEvent(excluded, ct)).Type.Should().Be("Probe");
                (await NextEvent(recipient, ct)).Type.Should().Be("Probe");

                foreach (RealtimeEnvelope envelope in delivered)
                {
                    envelope.TargetUserId.Should().Be(user.ToString());
                }

                HashSet<string> expected = ["InquiryCommentAdded", "NotificationCreated"];
                while (expected.Count > 0)
                {
                    ChannelMessage item = await published.ReadAsync(ct);
                    RealtimeEnvelope envelope = JsonSerializer.Deserialize<RealtimeEnvelope>(item.Message.ToString())!;
                    if (expected.Remove(envelope.Type))
                    {
                        envelope.TargetUserId.Should().Be(user.ToString());
                        envelope.Payload.ToString().Should().Be(delivered.Single(e => e.Type == envelope.Type).Payload.ToString());
                    }
                }
            }
            finally
            {
                await published.UnsubscribeAsync();
            }
        }
    }

    [Fact]
    public async Task ReadersSeeInternalCommentsEvenWhenTheyAlsoOwnTheInquiry()
    {
        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        deadline.CancelAfter(TimeSpan.FromMinutes(2));
        CancellationToken ct = deadline.Token;
        Guid tenant = Guid.NewGuid();
        Guid user = Guid.NewGuid();
        using HttpClient owner = Client(tenant, user, "user");
        using HttpClient dualRole = Client(tenant, user, "manager");
        using HttpClient reader = Client(tenant, Guid.NewGuid(), "manager");
        using HttpClient staff = Client(tenant, Guid.NewGuid(), "admin");
        Guid inquiry = await SubmitAsync(owner, user, ct);
        string path = $"{Root}/{inquiry}/comments";

        using StreamReader userEvents = await Subscribe(owner, ct);
        using StreamReader dualEvents = await Subscribe(dualRole, ct);
        using StreamReader readerEvents = await Subscribe(reader, ct);
        using HttpResponseMessage response = await staff.PostAsJsonAsync(path, new AddInquiryCommentRequest("staff only", true), ct);
        response.EnsureSuccessStatusCode();
        foreach (StreamReader events in new[] { dualEvents, readerEvents })
        {
            RealtimeEnvelope envelope = await NextEvent(events, ct);
            // The asynchronous staff alert for the submission can arrive after the stream opens.
            if (envelope.Type == "InquirySubmitted")
            {
                ((JsonElement)envelope.Payload).GetProperty("InquiryId").GetGuid().Should().Be(inquiry);
                envelope = await NextEvent(events, ct);
            }

            envelope.Type.Should().Be("InquiryCommentAdded");
            envelope.RequiredPermission.Should().Be(PermissionType.InquiriesRead);
            ((JsonElement)envelope.Payload).GetProperty("CommentContent").GetString().Should().Be("staff only");
        }

        await Probe(tenant, ct);
        (await NextEvent(userEvents, ct)).Type.Should().Be("Probe");
        (await owner.GetFromJsonAsync<InquiryCommentResponse[]>(path, ct)).Should().BeEmpty();
        foreach (HttpClient client in new[] { reader, dualRole })
        {
            (await client.GetFromJsonAsync<InquiryCommentResponse[]>(path, ct)).Should()
                .ContainSingle(row => row.Content == "staff only");
            using HttpResponseMessage denied = await client.PostAsJsonAsync(path, new AddInquiryCommentRequest("denied", true), ct);
            denied.StatusCode.Should().Be(System.Net.HttpStatusCode.Forbidden);
        }
    }

    private Task Probe(Guid tenant, CancellationToken ct) =>
        factory.Services.GetRequiredService<ISseDispatcher>()
            .SendToTenantAsync(tenant, RealtimeEnvelope.Create("Probe", "Probe", new { }), ct);

    private static async Task<StreamReader> Subscribe(HttpClient client, CancellationToken ct, string modules = "Inquiries,Notifications,Probe")
        => new(await client.GetStreamAsync($"/events?subscribe={modules}", ct));

    private static async Task<RealtimeEnvelope> NextEvent(StreamReader reader, CancellationToken ct)
    {
        while (await reader.ReadLineAsync(ct) is { } line)
        {
            if (line.StartsWith("data: ", StringComparison.Ordinal))
            {
                (await reader.ReadLineAsync(ct)).Should().BeEmpty();
                return JsonSerializer.Deserialize<RealtimeEnvelope>(line[6..])!;
            }
        }

        throw new EndOfStreamException("The authenticated SSE stream closed before the expected event.");
    }
}
