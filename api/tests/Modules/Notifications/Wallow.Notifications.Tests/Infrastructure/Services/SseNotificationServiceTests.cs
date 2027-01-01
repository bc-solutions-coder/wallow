using Microsoft.Extensions.Logging;
using NSubstitute.ExceptionExtensions;
using Wallow.Notifications.Infrastructure.Services;
using Wallow.Shared.Contracts.Realtime;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.Identity.Authorization;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Notifications.Tests.Infrastructure.Services;

public class SseNotificationServiceTests
{
    private readonly ITenantContext _tenant = Substitute.For<ITenantContext>();
    private readonly ISseDispatcher _dispatcher = Substitute.For<ISseDispatcher>();
    private readonly TimeProvider _timeProvider = Substitute.For<TimeProvider>();
    private readonly SseNotificationService _sut;

#pragma warning disable CA2000 // Test logger factory is not disposed.
    public SseNotificationServiceTests()
    {
        _tenant.IsResolved.Returns(true);
        _tenant.TenantId.Returns(TenantId.New());
        _timeProvider.GetUtcNow().Returns(new DateTimeOffset(2025, 6, 15, 12, 0, 0, TimeSpan.Zero));
        _sut = new SseNotificationService(
            _dispatcher,
            _tenant,
            _timeProvider,
            LoggerFactory.Create(b => b.AddSimpleConsole().SetMinimumLevel(LogLevel.Trace))
                .CreateLogger<SseNotificationService>());
    }
#pragma warning restore CA2000

    [Fact]
    public async Task SendToUserAsync_WithValidInput_DispatchesEnvelopeToUser()
    {
        Guid userId = Guid.NewGuid();

        await _sut.SendToUserAsync(userId, "Test Title", "Test Message", "info", cancellationToken: TestContext.Current.CancellationToken);

        await _dispatcher.Received(1).SendToTenantAsync(
            _tenant.TenantId.Value,
            Arg.Is<RealtimeEnvelope>(e =>
                e.TargetUserId == userId.ToString() &&
                e.RequiredPermission == PermissionType.NotificationRead &&
                e.Module == "Notifications" &&
                e.Type == "NotificationCreated"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SendToUserAsync_WhenDispatcherThrows_PropagatesException()
    {
        Guid userId = Guid.NewGuid();
        _dispatcher
            .SendToTenantAsync(Arg.Any<Guid>(), Arg.Any<RealtimeEnvelope>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("Connection lost"));

        Func<Task> act = () => _sut.SendToUserAsync(userId, "Title", "Message", "error");

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("Connection lost");
    }

    [Fact]
    public async Task SendToUserAsync_PassesCancellationToken_ToDispatcher()
    {
        Guid userId = Guid.NewGuid();
        using CancellationTokenSource cts = new();
        CancellationToken token = cts.Token;

        await _sut.SendToUserAsync(userId, "Title", "Message", "info", null, token);

        await _dispatcher.Received(1).SendToTenantAsync(
            Arg.Any<Guid>(),
            Arg.Any<RealtimeEnvelope>(),
            token);
    }

    [Fact]
    public async Task SendToUserAsync_UsesUserIdAsStringTarget()
    {
        Guid userId = Guid.NewGuid();

        await _sut.SendToUserAsync(userId, "Title", "Message", "info", cancellationToken: TestContext.Current.CancellationToken);

        await _dispatcher.Received(1).SendToTenantAsync(
            _tenant.TenantId.Value,
            Arg.Is<RealtimeEnvelope>(e => e.TargetUserId == userId.ToString()),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SendToUserAsync_EnvelopeContainsNotificationCreatedType()
    {
        Guid userId = Guid.NewGuid();
        RealtimeEnvelope? capturedEnvelope = null;
        await _dispatcher.SendToTenantAsync(
            Arg.Any<Guid>(),
            Arg.Do<RealtimeEnvelope>(e => capturedEnvelope = e),
            Arg.Any<CancellationToken>());

        await _sut.SendToUserAsync(userId, "My Title", "My Message", "warning", cancellationToken: TestContext.Current.CancellationToken);

        capturedEnvelope.Should().NotBeNull();
        capturedEnvelope!.Type.Should().Be("NotificationCreated");
        capturedEnvelope.Module.Should().Be("Notifications");
    }

    [Fact]
    public async Task SendToUserAsync_UsesTimeProviderForTimestamp()
    {
        DateTimeOffset fixedTime = new(2025, 6, 15, 12, 0, 0, TimeSpan.Zero);
        _timeProvider.GetUtcNow().Returns(fixedTime);
        Guid userId = Guid.NewGuid();

        await _sut.SendToUserAsync(userId, "Title", "Message", "info", cancellationToken: TestContext.Current.CancellationToken);

        _timeProvider.Received(1).GetUtcNow();
    }

    [Fact]
    public async Task SendToUserAsync_WithEmptyStrings_StillDispatches()
    {
        Guid userId = Guid.NewGuid();

        await _sut.SendToUserAsync(userId, string.Empty, string.Empty, string.Empty, cancellationToken: TestContext.Current.CancellationToken);

        await _dispatcher.Received(1).SendToTenantAsync(
            _tenant.TenantId.Value,
            Arg.Is<RealtimeEnvelope>(e => e.TargetUserId == userId.ToString()),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SendToUserAsync_LogsInformation()
    {
        FakeLogger<SseNotificationService> fakeLogger = new();
        SseNotificationService sut = new(_dispatcher, _tenant, _timeProvider, fakeLogger);
        Guid userId = Guid.NewGuid();

        await sut.SendToUserAsync(userId, "Log Title", "Log Message", "info", cancellationToken: TestContext.Current.CancellationToken);

        fakeLogger.LogEntries.Should().ContainSingle();
        FakeLogEntry entry = fakeLogger.LogEntries[0];
        entry.LogLevel.Should().Be(LogLevel.Information);
        entry.FormattedMessage.Should().NotContain(userId.ToString());
        entry.FormattedMessage.Should().NotContain("Log Title");
    }

    [Fact]
    public async Task SendToUserAsync_WithDefaultCancellationToken_UsesDefault()
    {
        Guid userId = Guid.NewGuid();

        await _sut.SendToUserAsync(userId, "Title", "Message", "info", cancellationToken: TestContext.Current.CancellationToken);

        await _dispatcher.Received(1).SendToTenantAsync(Arg.Any<Guid>(), Arg.Any<RealtimeEnvelope>(), TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task SendToUserAsync_MultipleCalls_DispatchesEachIndependently()
    {
        Guid userId1 = Guid.NewGuid();
        Guid userId2 = Guid.NewGuid();

        await _sut.SendToUserAsync(userId1, "Title1", "Msg1", "info", cancellationToken: TestContext.Current.CancellationToken);
        await _sut.SendToUserAsync(userId2, "Title2", "Msg2", "warning", cancellationToken: TestContext.Current.CancellationToken);

        await _dispatcher.Received(1).SendToTenantAsync(
            _tenant.TenantId.Value, Arg.Is<RealtimeEnvelope>(e => e.TargetUserId == userId1.ToString()), Arg.Any<CancellationToken>());
        await _dispatcher.Received(1).SendToTenantAsync(
            _tenant.TenantId.Value, Arg.Is<RealtimeEnvelope>(e => e.TargetUserId == userId2.ToString()), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UnresolvedTenantDoesNotBroadcastToOtherSessions()
    {
        _tenant.IsResolved.Returns(false);

        await _sut.SendToUserAsync(Guid.NewGuid(), "Title", "Message", "info", cancellationToken: TestContext.Current.CancellationToken);

        _dispatcher.ReceivedCalls().Should().BeEmpty();
    }

    private sealed class FakeLogEntry
    {
        public LogLevel LogLevel { get; init; }
        public string FormattedMessage { get; init; } = string.Empty;
    }

    private sealed class FakeLogger<T> : ILogger<T>
    {
        public List<FakeLogEntry> LogEntries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            LogEntries.Add(new FakeLogEntry
            {
                LogLevel = logLevel,
                FormattedMessage = formatter(state, exception)
            });
        }
    }
}
