using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute.ExceptionExtensions;
using StackExchange.Redis;
using Wallow.Api.Services;
using Wallow.Shared.Contracts.Realtime;

namespace Wallow.Api.Tests.Services;

public class RedisSseDispatcherTests
{
    private readonly IConnectionMultiplexer _redis = Substitute.For<IConnectionMultiplexer>();
    private readonly ISubscriber _subscriber = Substitute.For<ISubscriber>();
    private readonly RedisSseDispatcher _sut;
    private static readonly Guid _tenantId = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");

    public RedisSseDispatcherTests()
    {
        _redis.GetSubscriber().Returns(_subscriber);
        _sut = new RedisSseDispatcher(_redis, NullLogger<RedisSseDispatcher>.Instance);
    }

    [Fact]
    public async Task SendToTenantAsync_WithValidEnvelope_PublishesToTenantChannel()
    {
        RealtimeEnvelope envelope = RealtimeEnvelope.Create("Notifications", "TaskAssigned", new { TaskId = 42 });

        await _sut.SendToTenantAsync(_tenantId, envelope, TestContext.Current.CancellationToken);

        await _subscriber.Received(1).PublishAsync(
            Arg.Is<RedisChannel>(ch => ch == new RedisChannel($"sse:tenant:{_tenantId}", RedisChannel.PatternMode.Literal)),
            Arg.Is<RedisValue>(val => DeserializesBackToEnvelope(val, "Notifications", "TaskAssigned")),
            Arg.Any<CommandFlags>());
    }

    [Fact]
    public async Task SendToUserAsync_WithValidEnvelope_PublishesToUserChannel()
    {
        string userId = "user-42";
        RealtimeEnvelope envelope = RealtimeEnvelope.Create("Billing", "InvoiceCreated", new { InvoiceId = 7 });

        await _sut.SendToUserAsync(userId, envelope, TestContext.Current.CancellationToken);

        await _subscriber.Received(1).PublishAsync(
            Arg.Is<RedisChannel>(ch => ch == new RedisChannel($"sse:user:{userId}", RedisChannel.PatternMode.Literal)),
            Arg.Is<RedisValue>(val => DeserializesBackToEnvelope(val, "Billing", "InvoiceCreated")),
            Arg.Any<CommandFlags>());
    }

    [Fact]
    public async Task SendToTenantPermissionAsync_WithValidEnvelope_PublishesToTenantChannelWithPermission()
    {
        string permission = "billing:read";
        RealtimeEnvelope envelope = RealtimeEnvelope.Create("Billing", "InvoiceCreated", new { InvoiceId = 1 });

        await _sut.SendToTenantPermissionAsync(_tenantId, permission, envelope, TestContext.Current.CancellationToken);

        await _subscriber.Received(1).PublishAsync(
            Arg.Is<RedisChannel>(ch => ch == new RedisChannel($"sse:tenant:{_tenantId}", RedisChannel.PatternMode.Literal)),
            Arg.Is<RedisValue>(val => JsonContainsPermission(val, "billing:read")),
            Arg.Any<CommandFlags>());
    }

    [Fact]
    public async Task SendToTenantRoleAsync_DeliversOnlyToSubscribedRoleInTargetTenant()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        SseConnectionManager connections = new();
        connections.AddConnection("eligible", "u1", _tenantId, ["Identity"], [], ["Auditor"]);
        connections.AddConnection("wrong-role", "u2", _tenantId, ["Identity"], [], ["Member"]);
        connections.AddConnection("wrong-module", "u3", _tenantId, ["Billing"], [], ["Auditor"]);
        connections.AddConnection("wrong-tenant", "u4", Guid.NewGuid(), ["Identity"], [], ["Auditor"]);

        using SseRedisSubscriber subscriber = new(_redis, connections, NullLogger<SseRedisSubscriber>.Instance);
        try
        {
            Action<RedisChannel, RedisValue> deliver = await SubscribeToTenantMessagesAsync(subscriber, ct);
            List<(RedisChannel Channel, RedisValue Message)> published = [];
            _subscriber.PublishAsync(Arg.Any<RedisChannel>(), Arg.Any<RedisValue>(), Arg.Any<CommandFlags>())
                .Returns(call =>
                {
                    published.Add((call.Arg<RedisChannel>(), call.Arg<RedisValue>()));
                    return 1L;
                });

            RealtimeEnvelope envelope = RealtimeEnvelope.Create("Identity", "RoleChanged", new { UserId = "u1" });
            ISseDispatcher dispatcher = _sut.Should().BeAssignableTo<ISseDispatcher>().Which;
            await dispatcher.SendToTenantRoleAsync(_tenantId, "Auditor", envelope, ct);

            (RedisChannel channel, RedisValue message) = published.Should().ContainSingle().Which;
            channel.Should().Be(new RedisChannel($"sse:tenant:{_tenantId}", RedisChannel.PatternMode.Literal));
            deliver(channel, message);

            connections.GetReader("eligible")!.TryRead(out RealtimeEnvelope? received).Should().BeTrue();
            received!.RequiredRole.Should().Be("Auditor");
            received.Module.Should().Be(envelope.Module);
            received.Type.Should().Be(envelope.Type);
            connections.GetReader("wrong-role")!.TryRead(out _).Should().BeFalse();
            connections.GetReader("wrong-module")!.TryRead(out _).Should().BeFalse();
            connections.GetReader("wrong-tenant")!.TryRead(out _).Should().BeFalse();
        }
        finally
        {
            await subscriber.StopAsync(ct);
            connections.RemoveConnection("eligible");
            connections.RemoveConnection("wrong-role");
            connections.RemoveConnection("wrong-module");
            connections.RemoveConnection("wrong-tenant");
        }
    }

    [Fact]
    public async Task SendToTenantAsync_WhenRedisThrows_DoesNotRethrow()
    {
        _subscriber.PublishAsync(Arg.Any<RedisChannel>(), Arg.Any<RedisValue>(), Arg.Any<CommandFlags>())
            .ThrowsAsync(new RedisConnectionException(ConnectionFailureType.UnableToConnect, CommandFlags.None, "Connection refused"));

        RealtimeEnvelope envelope = RealtimeEnvelope.Create("Module", "Event", new { Id = 1 });

        Func<Task> act = () => _sut.SendToTenantAsync(_tenantId, envelope);

        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task SendToUserAsync_WhenRedisThrows_DoesNotRethrow()
    {
        _subscriber.PublishAsync(Arg.Any<RedisChannel>(), Arg.Any<RedisValue>(), Arg.Any<CommandFlags>())
            .ThrowsAsync(new RedisConnectionException(ConnectionFailureType.UnableToConnect, CommandFlags.None, "Connection refused"));

        RealtimeEnvelope envelope = RealtimeEnvelope.Create("Module", "Event", new { Id = 1 });

        Func<Task> act = () => _sut.SendToUserAsync("user-1", envelope);

        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task SendToTenantPermissionAsync_WhenRedisThrows_DoesNotRethrow()
    {
        _subscriber.PublishAsync(Arg.Any<RedisChannel>(), Arg.Any<RedisValue>(), Arg.Any<CommandFlags>())
            .ThrowsAsync(new RedisConnectionException(ConnectionFailureType.UnableToConnect, CommandFlags.None, "Connection refused"));

        RealtimeEnvelope envelope = RealtimeEnvelope.Create("Module", "Event", new { Id = 1 });

        Func<Task> act = () => _sut.SendToTenantPermissionAsync(_tenantId, "perm", envelope);

        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task SendToTenantRoleAsync_WhenRedisThrows_DoesNotRethrow()
    {
        _subscriber.PublishAsync(Arg.Any<RedisChannel>(), Arg.Any<RedisValue>(), Arg.Any<CommandFlags>())
            .ThrowsAsync(new RedisConnectionException(ConnectionFailureType.UnableToConnect, CommandFlags.None, "Connection refused"));

        RealtimeEnvelope envelope = RealtimeEnvelope.Create("Module", "Event", new { Id = 1 });

        Func<Task> act = () => _sut.SendToTenantRoleAsync(_tenantId, "Admin", envelope);

        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task SendToTenantPermissionAsync_SerializedJson_ContainsRequiredPermissionValue()
    {
        string permission = "inquiries:manage";
        RealtimeEnvelope envelope = RealtimeEnvelope.Create("Inquiries", "CommentAdded", new { InquiryId = 5 });
        RedisValue capturedValue = default;

        _subscriber.PublishAsync(Arg.Any<RedisChannel>(), Arg.Any<RedisValue>(), Arg.Any<CommandFlags>())
            .Returns(callInfo =>
            {
                capturedValue = callInfo.Arg<RedisValue>();
                return 1L;
            });

        await _sut.SendToTenantPermissionAsync(_tenantId, permission, envelope, TestContext.Current.CancellationToken);

        string json = capturedValue.ToString();
        json.Should().Contain("inquiries:manage");
    }

    [Fact]
    public async Task SendToTenantAsync_SerializedJson_DeserializesToMatchingEnvelope()
    {
        RealtimeEnvelope envelope = RealtimeEnvelope.Create("Notifications", "Alert", new { Message = "hello" });
        RedisValue capturedValue = default;

        _subscriber.PublishAsync(Arg.Any<RedisChannel>(), Arg.Any<RedisValue>(), Arg.Any<CommandFlags>())
            .Returns(callInfo =>
            {
                capturedValue = callInfo.Arg<RedisValue>();
                return 1L;
            });

        await _sut.SendToTenantAsync(_tenantId, envelope, TestContext.Current.CancellationToken);

        RealtimeEnvelope? deserialized = JsonSerializer.Deserialize<RealtimeEnvelope>(capturedValue.ToString());
        deserialized.Should().NotBeNull();
        deserialized!.Type.Should().Be("Alert");
        deserialized.Module.Should().Be("Notifications");
    }

    private static bool DeserializesBackToEnvelope(RedisValue value, string expectedModule, string expectedType)
    {
        try
        {
            RealtimeEnvelope? envelope = JsonSerializer.Deserialize<RealtimeEnvelope>(value.ToString());
            return envelope is not null && envelope.Module == expectedModule && envelope.Type == expectedType;
        }
        catch
        {
            return false;
        }
    }

    private static bool JsonContainsPermission(RedisValue value, string permission)
    {
        string json = value.ToString();
        return json.Contains(permission, StringComparison.Ordinal);
    }

    private async Task<Action<RedisChannel, RedisValue>> SubscribeToTenantMessagesAsync(
        SseRedisSubscriber subscriber, CancellationToken ct)
    {
        TaskCompletionSource<Action<RedisChannel, RedisValue>> ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _subscriber.SubscribeAsync(
            Arg.Is<RedisChannel>(channel => channel.ToString() == "sse:tenant:*"),
            Arg.Do<Action<RedisChannel, RedisValue>>(callback => ready.TrySetResult(callback)),
            Arg.Any<CommandFlags>()).Returns(Task.CompletedTask);

        await subscriber.StartAsync(ct);
        return await ready.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
    }
}
