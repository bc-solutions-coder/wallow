using FluentValidation;
using Wallow.Notifications.Application.Channels.Sms.Delivery;
using Wallow.Notifications.Application.Channels.Sms.Interfaces;
using Wallow.Notifications.Application.Preferences.Interfaces;
using Wallow.Notifications.Domain.Channels.Sms.Entities;
using Wallow.Notifications.Domain.Channels.Sms.Enums;
using Wallow.Notifications.Domain.Preferences;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Notifications.Tests.Application.Delivery.Sms;

public class SmsDeliveryServiceTests
{
    private readonly ISmsMessageRepository _smsMessageRepository = Substitute.For<ISmsMessageRepository>();
    private readonly ISmsProvider _smsProvider = Substitute.For<ISmsProvider>();
    private readonly ITenantContext _tenantContext = Substitute.For<ITenantContext>();
    private readonly TimeProvider _timeProvider = Substitute.For<TimeProvider>();
    private readonly INotificationPreferenceChecker _preferenceChecker = Substitute.For<INotificationPreferenceChecker>();
    private readonly SmsDeliveryService _service;

    public SmsDeliveryServiceTests()
    {
        _timeProvider.GetUtcNow().Returns(DateTimeOffset.UtcNow);
        _tenantContext.TenantId.Returns(TenantId.New());
        _service = new SmsDeliveryService(
            new SmsDeliveryValidator(),
            _smsMessageRepository,
            _smsProvider,
            _tenantContext,
            _timeProvider,
            _preferenceChecker);
    }

    [Fact]
    public async Task SendAsync_WithValidRequest_SendsSmsAndSaves()
    {
        SmsDelivery request = new("+12025550100", "Hello!", null);

        _smsProvider.SendAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new SmsDeliveryResult(true, "SM123", null));

        CancellationToken ct = TestContext.Current.CancellationToken;
        TenantId tenantId = _tenantContext.TenantId;

        await _service.SendAsync(request, ct);

        Received.InOrder(() =>
        {
            _smsMessageRepository.Add(Arg.Any<SmsMessage>());
            _smsMessageRepository.SaveChangesAsync(ct);
            _smsProvider.SendAsync("+12025550100", "Hello!", ct);
            _smsMessageRepository.SaveChangesAsync(ct);
        });
        _smsMessageRepository.Received(1).Add(Arg.Is<SmsMessage>(item =>
            item.TenantId == tenantId && item.Status == SmsStatus.Sent));
    }

    [Fact]
    public async Task SendAsync_WhenPreferenceDisabled_SkipsSms()
    {
        UserId userId = new(Guid.NewGuid());
        SmsDelivery request = new("+12025550100", "Hello!", null, userId, "Alert");

        _preferenceChecker
            .IsChannelEnabledAsync(userId, ChannelType.Sms, "Alert", Arg.Any<CancellationToken>())
            .Returns(false);

        await _service.SendAsync(request, TestContext.Current.CancellationToken);

        _smsMessageRepository.DidNotReceive().Add(Arg.Any<SmsMessage>());
        await _smsProvider.DidNotReceive().SendAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(false, "SMS submission failed.")]
    [InlineData(true, "provider-suppressed")]
    public async Task SendAsync_WhenProviderDoesNotSend_RecordsOnlySafeReasons(bool suppressed, string reason)
    {
        SmsDelivery request = new("+12025550100", "Hello!", null);

        _smsProvider.SendAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new SmsDeliveryResult(false, null, "private", Suppressed: suppressed));
        SmsMessage? stored = null;
        _smsMessageRepository.Add(Arg.Do<SmsMessage>(message => stored = message));

        await _service.SendAsync(request, TestContext.Current.CancellationToken);

        stored!.Status.Should().Be(SmsStatus.Failed);
        stored.FailureReason.Should().Be(reason);
        stored.EraseContent();
        stored.FailureReason.Should().Be(reason);
        await _smsMessageRepository.Received(2).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SendAsync_WhenProviderThrows_MarksSmsAsFailed()
    {
        SmsDelivery request = new("+12025550100", "Hello!", null);

        _smsProvider.SendAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns<Task<SmsDeliveryResult>>(Task.FromException<SmsDeliveryResult>(new InvalidOperationException("Network error")));

        await _service.SendAsync(request, TestContext.Current.CancellationToken);

        _smsMessageRepository.Received(1).Add(Arg.Is<SmsMessage>(item => item.Status == SmsStatus.Failed));
        await _smsMessageRepository.Received(2).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SendAsync_WhenNoUserIdOrNotificationType_SkipsPreferenceCheck()
    {
        SmsDelivery request = new("+12025550100", "Hello!");

        _smsProvider.SendAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new SmsDeliveryResult(true, "SM123", null));

        await _service.SendAsync(request, TestContext.Current.CancellationToken);

        await _preferenceChecker.DidNotReceive().IsChannelEnabledAsync(
            Arg.Any<UserId>(), Arg.Any<ChannelType>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SendAsync_InvalidRequest_RejectsBeforePersistenceOrDelivery()
    {
        SmsDelivery request = new("+12025550100", "");

        await Assert.ThrowsAsync<ValidationException>(() => _service.SendAsync(request, TestContext.Current.CancellationToken));

        _smsMessageRepository.ReceivedCalls().Should().BeEmpty();
        _smsProvider.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task SendAsync_WhenSaveFails_PropagatesBeforeDelivery()
    {
        SmsDelivery request = new("+12025550100", "Body");
        CancellationToken ct = TestContext.Current.CancellationToken;
        _smsMessageRepository.SaveChangesAsync(ct).Returns(Task.FromException(new InvalidOperationException("Save failed")));

        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.SendAsync(request, ct));

        _smsProvider.ReceivedCalls().Should().BeEmpty();
    }
}
