using Microsoft.Extensions.Logging;
using Wallow.Notifications.Application.Channels.Push.Interfaces;
using Wallow.Notifications.Domain.Channels.Push.Entities;
using Wallow.Notifications.Infrastructure.Services;
using Wallow.Shared.Kernel.Identity;

namespace Wallow.Notifications.Tests.Infrastructure.Services;

public class LogPushProviderTests
{
#pragma warning disable CA2000 // Test logger factory is not disposed.
    private readonly LogPushProvider _provider = new(
        LoggerFactory.Create(b => b.AddSimpleConsole().SetMinimumLevel(LogLevel.Trace))
            .CreateLogger<LogPushProvider>());
#pragma warning restore CA2000

    [Fact]
    public async Task SendAsync_AlwaysReturnsSuppression()
    {
        PushMessage message = PushMessage.Create(
            TenantId.New(), new UserId(Guid.NewGuid()), "Test Title", "Test Body", TimeProvider.System);

        PushDeliveryResult result = await _provider.SendAsync(message, "device-token-abc", TestContext.Current.CancellationToken);

        result.Success.Should().BeFalse();
        result.Suppressed.Should().BeTrue();
        result.ErrorMessage.Should().Be("push-suppressed");
    }

    [Fact]
    public async Task SendAsync_WithDifferentDeviceToken_ReturnsSuppression()
    {
        PushMessage message = PushMessage.Create(
            TenantId.New(), new UserId(Guid.NewGuid()), "Alert", "Something happened", TimeProvider.System);

        PushDeliveryResult result = await _provider.SendAsync(message, "another-device-token-xyz", TestContext.Current.CancellationToken);

        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().Be("push-suppressed");
    }

    [Fact]
    public async Task SendAsync_WithMinimalBody_ReturnsSuppression()
    {
        PushMessage message = PushMessage.Create(
            TenantId.New(), new UserId(Guid.NewGuid()), "Title Only", ".", TimeProvider.System);

        PushDeliveryResult result = await _provider.SendAsync(message, "device-token", TestContext.Current.CancellationToken);

        result.Success.Should().BeFalse();
    }

    [Fact]
    public async Task SendAsync_WithCancellationToken_ReturnsSuppression()
    {
        PushMessage message = PushMessage.Create(
            TenantId.New(), new UserId(Guid.NewGuid()), "Test", "Body", TimeProvider.System);
        using CancellationTokenSource cts = new();

        PushDeliveryResult result = await _provider.SendAsync(message, "device-token", cts.Token);

        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().Be("push-suppressed");
    }

    [Fact]
    public async Task SendAsync_WithLongTitle_ReturnsSuppression()
    {
        string longTitle = new string('A', 500);
        PushMessage message = PushMessage.Create(
            TenantId.New(), new UserId(Guid.NewGuid()), longTitle, "Body", TimeProvider.System);

        PushDeliveryResult result = await _provider.SendAsync(message, "device-token", TestContext.Current.CancellationToken);

        result.Success.Should().BeFalse();
    }

    [Fact]
    public async Task SendAsync_LogsSuppressionWithoutDeviceTokenOrMessageDetails()
    {
        FakeLogger<LogPushProvider> fakeLogger = new();
        LogPushProvider provider = new(fakeLogger);
        PushMessage message = PushMessage.Create(
            TenantId.New(), new UserId(Guid.NewGuid()), "Alert Title", "Alert Body", TimeProvider.System);

        await provider.SendAsync(message, "device-abc-123", TestContext.Current.CancellationToken);

        fakeLogger.LogEntries.Should().ContainSingle();
        FakeLogEntry entry = fakeLogger.LogEntries[0];
        entry.LogLevel.Should().Be(LogLevel.Information);
        entry.FormattedMessage.Should().Contain("suppressed").And.NotContain("device-abc-123");
        entry.FormattedMessage.Should().NotContain("Alert Title");
        entry.FormattedMessage.Should().NotContain("Alert Body");
    }

    [Fact]
    public async Task SendAsync_WithEmptyDeviceToken_StillReturnsSuppression()
    {
        PushMessage message = PushMessage.Create(
            TenantId.New(), new UserId(Guid.NewGuid()), "Title", "Body", TimeProvider.System);

        PushDeliveryResult result = await _provider.SendAsync(message, string.Empty, TestContext.Current.CancellationToken);

        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().Be("push-suppressed");
    }

    [Fact]
    public async Task SendAsync_WithLongBody_ReturnsSuppression()
    {
        string longBody = new string('B', 2000);
        PushMessage message = PushMessage.Create(
            TenantId.New(), new UserId(Guid.NewGuid()), "Title", longBody, TimeProvider.System);

        PushDeliveryResult result = await _provider.SendAsync(message, "device-token", TestContext.Current.CancellationToken);

        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().Be("push-suppressed");
    }

    [Fact]
    public async Task SendAsync_MultipleCalls_EachReturnsIndependentSuppression()
    {
        PushMessage message1 = PushMessage.Create(
            TenantId.New(), new UserId(Guid.NewGuid()), "First", "Body1", TimeProvider.System);
        PushMessage message2 = PushMessage.Create(
            TenantId.New(), new UserId(Guid.NewGuid()), "Second", "Body2", TimeProvider.System);

        PushDeliveryResult result1 = await _provider.SendAsync(message1, "token-1", TestContext.Current.CancellationToken);
        PushDeliveryResult result2 = await _provider.SendAsync(message2, "token-2", TestContext.Current.CancellationToken);

        result1.Success.Should().BeFalse();
        result2.Success.Should().BeFalse();
        result1.ErrorMessage.Should().Be("push-suppressed");
        result2.ErrorMessage.Should().Be("push-suppressed");
    }

    [Fact]
    public async Task SendAsync_ConcurrentCalls_AllReturnSuppression()
    {
        Task<PushDeliveryResult>[] tasks = Enumerable.Range(0, 10)
            .Select(i =>
            {
                PushMessage msg = PushMessage.Create(
                    TenantId.New(), new UserId(Guid.NewGuid()), $"Title-{i}", $"Body-{i}", TimeProvider.System);
                return _provider.SendAsync(msg, $"token-{i}");
            })
            .ToArray();

        PushDeliveryResult[] results = await Task.WhenAll(tasks);

        results.Should().AllSatisfy(r =>
        {
            r.Success.Should().BeFalse();
            r.ErrorMessage.Should().Be("push-suppressed");
        });
    }

    [Fact]
    public async Task SendAsync_LogsOncePerCall()
    {
        FakeLogger<LogPushProvider> fakeLogger = new();
        LogPushProvider provider = new(fakeLogger);
        PushMessage message1 = PushMessage.Create(
            TenantId.New(), new UserId(Guid.NewGuid()), "T1", "B1", TimeProvider.System);
        PushMessage message2 = PushMessage.Create(
            TenantId.New(), new UserId(Guid.NewGuid()), "T2", "B2", TimeProvider.System);

        await provider.SendAsync(message1, "tok-1", TestContext.Current.CancellationToken);
        await provider.SendAsync(message2, "tok-2", TestContext.Current.CancellationToken);

        fakeLogger.LogEntries.Should().HaveCount(2);
    }

    [Fact]
    public async Task SendAsync_ReturnsCompletedTask_Synchronously()
    {
        PushMessage message = PushMessage.Create(
            TenantId.New(), new UserId(Guid.NewGuid()), "Title", "Body", TimeProvider.System);

        Task<PushDeliveryResult> task = _provider.SendAsync(message, "device-token", TestContext.Current.CancellationToken);

        task.IsCompletedSuccessfully.Should().BeTrue();
        PushDeliveryResult result = await task;
        result.Success.Should().BeFalse();
    }

#pragma warning disable CA2000 // Test logger factory is not disposed.
    [Fact]
    public async Task SendAsync_WithLoggingDisabled_StillReturnsSuppression()
    {
        LogPushProvider provider = new(
            LoggerFactory.Create(b => b.AddSimpleConsole().SetMinimumLevel(LogLevel.None))
                .CreateLogger<LogPushProvider>());
        PushMessage message = PushMessage.Create(
            TenantId.New(), new UserId(Guid.NewGuid()), "Title", "Body", TimeProvider.System);

        PushDeliveryResult result = await provider.SendAsync(message, "device-token", TestContext.Current.CancellationToken);

        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().Be("push-suppressed");
    }
#pragma warning restore CA2000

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
