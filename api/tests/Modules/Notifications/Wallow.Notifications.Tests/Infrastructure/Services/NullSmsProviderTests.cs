using Microsoft.Extensions.Logging;
using Wallow.Notifications.Application.Channels.Sms.Interfaces;
using Wallow.Notifications.Infrastructure.Services;

namespace Wallow.Notifications.Tests.Infrastructure.Services;

public class NullSmsProviderTests
{
#pragma warning disable CA2000 // Test logger factory is not disposed.
    private readonly NullSmsProvider _provider = new(
        LoggerFactory.Create(b => b.AddSimpleConsole().SetMinimumLevel(LogLevel.Trace))
            .CreateLogger<NullSmsProvider>());
#pragma warning restore CA2000

    [Fact]
    public async Task SendAsync_AlwaysReturnsSuppression()
    {
        SmsDeliveryResult result = await _provider.SendAsync("+12025550100", "Test message", TestContext.Current.CancellationToken);

        result.Success.Should().BeFalse();
        result.Suppressed.Should().BeTrue();
        result.MessageSid.Should().BeNull();
        result.ErrorMessage.Should().Be("sms-suppressed");
    }

    [Fact]
    public async Task SendAsync_WithDifferentInput_ReturnsSuppression()
    {
        SmsDeliveryResult result = await _provider.SendAsync("+447911123456", "Another message", TestContext.Current.CancellationToken);

        result.Success.Should().BeFalse();
    }

    [Fact]
    public async Task SendAsync_WithCancellationToken_ReturnsSuppression()
    {
        using CancellationTokenSource cts = new();

        SmsDeliveryResult result = await _provider.SendAsync("+12025550100", "Test", cts.Token);

        result.Success.Should().BeFalse();
        result.MessageSid.Should().BeNull();
        result.ErrorMessage.Should().Be("sms-suppressed");
    }

    [Fact]
    public async Task SendAsync_WithEmptyBody_ReturnsSuppression()
    {
        SmsDeliveryResult result = await _provider.SendAsync("+12025550100", string.Empty, TestContext.Current.CancellationToken);

        result.Success.Should().BeFalse();
        result.MessageSid.Should().BeNull();
    }

    [Fact]
    public async Task SendAsync_WithLongMessage_ReturnsSuppression()
    {
        string longMessage = new string('X', 1600);

        SmsDeliveryResult result = await _provider.SendAsync("+12025550100", longMessage, TestContext.Current.CancellationToken);

        result.Success.Should().BeFalse();
        result.MessageSid.Should().BeNull();
        result.ErrorMessage.Should().Be("sms-suppressed");
    }

    [Fact]
    public async Task SendAsync_MultipleCalls_EachReturnsIndependentSuppression()
    {
        SmsDeliveryResult result1 = await _provider.SendAsync("+11111111111", "First", TestContext.Current.CancellationToken);
        SmsDeliveryResult result2 = await _provider.SendAsync("+22222222222", "Second", TestContext.Current.CancellationToken);

        result1.Success.Should().BeFalse();
        result2.Success.Should().BeFalse();
        result1.MessageSid.Should().BeNull();
        result2.MessageSid.Should().BeNull();
    }

    [Fact]
    public async Task SendAsync_LogsSuppressionWithoutRecipientOrBody()
    {
        FakeLogger<NullSmsProvider> fakeLogger = new();
        NullSmsProvider provider = new(fakeLogger);

        await provider.SendAsync("+15551234567", "Hello there", TestContext.Current.CancellationToken);

        fakeLogger.LogEntries.Should().ContainSingle();
        FakeLogEntry entry = fakeLogger.LogEntries[0];
        entry.LogLevel.Should().Be(LogLevel.Information);
        entry.FormattedMessage.Should().NotContain("+15551234567");
        entry.FormattedMessage.Should().NotContain("Hello there");
    }

    [Fact]
    public async Task SendAsync_LogsOncePerCall()
    {
        FakeLogger<NullSmsProvider> fakeLogger = new();
        NullSmsProvider provider = new(fakeLogger);

        await provider.SendAsync("+11111111111", "First", TestContext.Current.CancellationToken);
        await provider.SendAsync("+22222222222", "Second", TestContext.Current.CancellationToken);

        fakeLogger.LogEntries.Should().HaveCount(2);
    }

    [Fact]
    public async Task SendAsync_WithEmptyPhoneNumber_StillReturnsSuppression()
    {
        SmsDeliveryResult result = await _provider.SendAsync(string.Empty, "Body text", TestContext.Current.CancellationToken);

        result.Success.Should().BeFalse();
        result.MessageSid.Should().BeNull();
        result.ErrorMessage.Should().Be("sms-suppressed");
    }

    [Fact]
    public async Task SendAsync_ConcurrentCalls_AllReturnSuppression()
    {
        Task<SmsDeliveryResult>[] tasks = Enumerable.Range(0, 10)
            .Select(i => _provider.SendAsync($"+1555000{i:D4}", $"Message {i}"))
            .ToArray();

        SmsDeliveryResult[] results = await Task.WhenAll(tasks);

        results.Should().AllSatisfy(r =>
        {
            r.Success.Should().BeFalse();
            r.MessageSid.Should().BeNull();
            r.ErrorMessage.Should().Be("sms-suppressed");
        });
    }

    [Fact]
    public async Task SendAsync_ReturnsCompletedTask_Synchronously()
    {
        Task<SmsDeliveryResult> task = _provider.SendAsync("+12025550100", "Test", TestContext.Current.CancellationToken);

        task.IsCompletedSuccessfully.Should().BeTrue();
        SmsDeliveryResult result = await task;
        result.Success.Should().BeFalse();
    }

#pragma warning disable CA2000 // Test logger factory is not disposed.
    [Fact]
    public async Task SendAsync_WithLoggingDisabled_StillReturnsSuppression()
    {
        NullSmsProvider provider = new(
            LoggerFactory.Create(b => b.AddSimpleConsole().SetMinimumLevel(LogLevel.None))
                .CreateLogger<NullSmsProvider>());

        SmsDeliveryResult result = await provider.SendAsync("+12025550100", "Test message", TestContext.Current.CancellationToken);

        result.Success.Should().BeFalse();
        result.MessageSid.Should().BeNull();
        result.ErrorMessage.Should().Be("sms-suppressed");
    }
#pragma warning restore CA2000

    [Fact]
    public async Task SendAsync_LogMessageContainsSuppressedIndicator()
    {
        FakeLogger<NullSmsProvider> fakeLogger = new();
        NullSmsProvider provider = new(fakeLogger);

        await provider.SendAsync("+10000000000", "Test body", TestContext.Current.CancellationToken);

        fakeLogger.LogEntries[0].FormattedMessage.Should().Contain("suppressed");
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
