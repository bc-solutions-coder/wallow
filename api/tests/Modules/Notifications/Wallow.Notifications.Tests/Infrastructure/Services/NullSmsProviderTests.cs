using Microsoft.Extensions.Logging;
using Wallow.Notifications.Application.Channels.Sms.Interfaces;
using Wallow.Notifications.Infrastructure.Services;
using Wallow.Tests.Common;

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
        RecordingLogger<NullSmsProvider> logger = new();
        NullSmsProvider provider = new(logger);

        await provider.SendAsync("+15551234567", "Hello there", TestContext.Current.CancellationToken);

        logger.Entries.Should().ContainSingle();
        LogEntry entry = logger.Entries[0];
        entry.Level.Should().Be(LogLevel.Information);
        entry.Message.Should().NotContain("+15551234567");
        entry.Message.Should().NotContain("Hello there");
    }

    [Fact]
    public async Task SendAsync_LogsOncePerCall()
    {
        RecordingLogger<NullSmsProvider> logger = new();
        NullSmsProvider provider = new(logger);

        await provider.SendAsync("+11111111111", "First", TestContext.Current.CancellationToken);
        await provider.SendAsync("+22222222222", "Second", TestContext.Current.CancellationToken);

        logger.Entries.Should().HaveCount(2);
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
        RecordingLogger<NullSmsProvider> logger = new();
        NullSmsProvider provider = new(logger);

        await provider.SendAsync("+10000000000", "Test body", TestContext.Current.CancellationToken);

        logger.Entries[0].Message.Should().Contain("suppressed");
    }
}
