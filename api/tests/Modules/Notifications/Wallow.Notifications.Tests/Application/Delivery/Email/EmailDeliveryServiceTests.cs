using FluentValidation;
using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Notifications.Application.Channels.Email.Interfaces;
using Wallow.Notifications.Application.Preferences.Interfaces;
using Wallow.Notifications.Domain.Channels.Email.Entities;
using Wallow.Notifications.Domain.Channels.Email.Enums;
using Wallow.Notifications.Domain.Preferences;
using Wallow.Shared.Contracts.Notifications.Email;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Notifications.Tests.Application.Delivery.Email;

public class EmailDeliveryServiceTests
{
    private readonly IEmailMessageRepository _emailMessageRepository = Substitute.For<IEmailMessageRepository>();
    private readonly IEmailService _emailService = Substitute.For<IEmailService>();
    private readonly ITenantContext _tenantContext = Substitute.For<ITenantContext>();
    private readonly TimeProvider _timeProvider = Substitute.For<TimeProvider>();
    private readonly INotificationPreferenceChecker _preferenceChecker = Substitute.For<INotificationPreferenceChecker>();
    private readonly EmailDeliveryService _service;

    public EmailDeliveryServiceTests()
    {
        _timeProvider.GetUtcNow().Returns(DateTimeOffset.UtcNow);
        _tenantContext.TenantId.Returns(TenantId.New());
        _tenantContext.IsResolved.Returns(true);
        _service = new EmailDeliveryService(
            new EmailDeliveryValidator(),
            _emailMessageRepository,
            _emailService,
            _tenantContext,
            _timeProvider,
            _preferenceChecker);
    }

    [Fact]
    public async Task AccountVerificationNeverWritesAnUnownedRetryRow()
    {
        _tenantContext.IsResolved.Returns(false);
        _tenantContext.IsManagement.Returns(true);
        EmailDelivery request = new("user@test.com", null, "Verify", "Confirmation link");

        await _service.SendAsync(request, TestContext.Current.CancellationToken);

        _emailMessageRepository.ReceivedCalls().Should().BeEmpty();
        await _emailService.Received().SendAsync(request.To, null, request.Subject, request.Body, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SendAsync_WithValidRequest_SendsEmailAndSaves()
    {
        EmailDelivery request = new("user@test.com", null, "Welcome", "Hello!");

        CancellationToken ct = TestContext.Current.CancellationToken;
        TenantId tenantId = _tenantContext.TenantId;

        await _service.SendAsync(request, ct);

        Received.InOrder(() =>
        {
            _emailMessageRepository.Add(Arg.Any<EmailMessage>());
            _emailMessageRepository.SaveChangesAsync(ct);
            _emailService.SendAsync("user@test.com", null, "Welcome", "Hello!", ct);
            _emailMessageRepository.SaveChangesAsync(ct);
        });
        _emailMessageRepository.Received(1).Add(Arg.Is<EmailMessage>(item =>
            item.TenantId == tenantId && item.Status == EmailStatus.Sent));
    }

    [Fact]
    public async Task SendAsync_WhenPreferenceDisabled_SkipsEmail()
    {
        UserId userId = new(Guid.NewGuid());
        EmailDelivery request = new("user@test.com", null, "Subject", "Body",
            UserId: userId, NotificationType: "InvoiceCreated");

        _preferenceChecker
            .IsChannelEnabledAsync(userId, ChannelType.Email, "InvoiceCreated", Arg.Any<CancellationToken>())
            .Returns(false);

        await _service.SendAsync(request, TestContext.Current.CancellationToken);

        _emailMessageRepository.DidNotReceive().Add(Arg.Any<EmailMessage>());
        await _emailService.DidNotReceive().SendAsync(
            Arg.Any<string>(), Arg.Any<string?>(),
            Arg.Any<string>(), Arg.Any<string>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SendAsync_WhenEmailServiceThrows_MarksEmailAsFailed()
    {
        EmailDelivery request = new("user@test.com", null, "Subject", "Body");

        _emailService
            .SendAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns<Task>(Task.FromException(new InvalidOperationException("SMTP error")));

        await _service.SendAsync(request, TestContext.Current.CancellationToken);

        _emailMessageRepository.Received(1).Add(Arg.Is<EmailMessage>(item => item.Status == EmailStatus.Failed));
        await _emailMessageRepository.Received(2).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SendAsync_WithFromAddress_PassesFromToEmailService()
    {
        EmailDelivery request = new("to@test.com", "from@test.com", "Subject", "Body");

        await _service.SendAsync(request, TestContext.Current.CancellationToken);

        await _emailService.Received(1).SendAsync(
            "to@test.com", "from@test.com", "Subject", "Body",
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SendAsync_WhenNoUserIdOrNotificationType_SkipsPreferenceCheck()
    {
        EmailDelivery request = new("user@test.com", null, "Subject", "Body");

        await _service.SendAsync(request, TestContext.Current.CancellationToken);

        await _preferenceChecker.DidNotReceive().IsChannelEnabledAsync(
            Arg.Any<UserId>(), Arg.Any<ChannelType>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SendAsync_InvalidRequest_RejectsBeforePersistenceOrDelivery()
    {
        EmailDelivery request = new("to@test.com", null, "Hello\r\nBcc: other@test.com", "Body");

        await Assert.ThrowsAsync<ValidationException>(() => _service.SendAsync(request, TestContext.Current.CancellationToken));

        _emailMessageRepository.ReceivedCalls().Should().BeEmpty();
        _emailService.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task SendAsync_WhenSaveFails_PropagatesBeforeDelivery()
    {
        EmailDelivery request = new("to@test.com", null, "Hello", "Body");
        CancellationToken ct = TestContext.Current.CancellationToken;
        _emailMessageRepository.SaveChangesAsync(ct).Returns(Task.FromException(new InvalidOperationException("Save failed")));

        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.SendAsync(request, ct));

        _emailService.ReceivedCalls().Should().BeEmpty();
    }
}
