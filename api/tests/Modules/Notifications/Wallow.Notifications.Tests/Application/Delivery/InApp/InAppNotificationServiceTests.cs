using FluentValidation;
using Wallow.Notifications.Application.Channels.InApp.Delivery;
using Wallow.Notifications.Application.Channels.InApp.Interfaces;
using Wallow.Notifications.Domain.Channels.InApp.Entities;
using Wallow.Notifications.Domain.Enums;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Notifications.Tests.Application.Delivery.InApp;

public class InAppNotificationServiceTests
{
    private readonly INotificationRepository _notificationRepository = Substitute.For<INotificationRepository>();
    private readonly INotificationService _notificationService = Substitute.For<INotificationService>();
    private readonly ITenantContext _tenantContext = Substitute.For<ITenantContext>();
    private readonly TimeProvider _timeProvider = Substitute.For<TimeProvider>();
    private readonly InAppNotificationService _service;

    public InAppNotificationServiceTests()
    {
        _timeProvider.GetUtcNow().Returns(DateTimeOffset.UtcNow);
        _tenantContext.TenantId.Returns(TenantId.New());
        _service = new InAppNotificationService(
            new InAppNotificationValidator(),
            _notificationRepository,
            _notificationService,
            _tenantContext,
            _timeProvider);
    }

    [Fact]
    public async Task SendAsync_WithValidRequest_CreatesAndSavesNotification()
    {
        InAppNotification request = new(
            UserId: Guid.NewGuid(),
            Type: NotificationType.TaskAssigned,
            Title: "Task Assigned",
            Message: "You have a new task");

        await _service.SendAsync(request, TestContext.Current.CancellationToken);

        _notificationRepository.Received(1).Add(Arg.Any<Notification>());
        await _notificationRepository.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SendAsync_WithValidRequest_SendsRealtimeNotification()
    {
        Guid userId = Guid.NewGuid();
        InAppNotification request = new(
            UserId: userId,
            Type: NotificationType.Mention,
            Title: "You were mentioned",
            Message: "Someone mentioned you");

        CancellationToken ct = TestContext.Current.CancellationToken;
        await _service.SendAsync(request, ct);

        Received.InOrder(() =>
        {
            _notificationRepository.SaveChangesAsync(ct);
            _notificationService.SendToUserAsync(
                userId, request.Title, request.Message, NotificationType.Mention.ToString(), request.ActionUrl, ct);
        });
    }

    [Fact]
    public async Task SendAsync_PersistsCorrectNotificationData()
    {
        Guid userId = Guid.NewGuid();
        InAppNotification request = new(
            UserId: userId,
            Type: NotificationType.SystemAlert,
            Title: "System Alert",
            Message: "System maintenance tonight");

        await _service.SendAsync(request, TestContext.Current.CancellationToken);

        TenantId tenantId = _tenantContext.TenantId;
        _notificationRepository.Received(1).Add(Arg.Is<Notification>(item =>
            item.TenantId == tenantId &&
            item.UserId == userId &&
            item.Title == "System Alert" &&
            item.Message == "System maintenance tonight" &&
            !item.IsRead));
    }

    [Fact]
    public async Task SendAsync_InvalidRequest_RejectsBeforePersistenceOrDelivery()
    {
        InAppNotification request = new(Guid.Empty, NotificationType.Mention, "Title", "Body");

        await Assert.ThrowsAsync<ValidationException>(() => _service.SendAsync(request, TestContext.Current.CancellationToken));

        _notificationRepository.ReceivedCalls().Should().BeEmpty();
        _notificationService.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task SendAsync_WhenSaveFails_PropagatesBeforeDelivery()
    {
        InAppNotification request = new(Guid.NewGuid(), NotificationType.Mention, "Title", "Body");
        CancellationToken ct = TestContext.Current.CancellationToken;
        _notificationRepository.SaveChangesAsync(ct).Returns(Task.FromException(new InvalidOperationException("Save failed")));

        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.SendAsync(request, ct));

        _notificationService.ReceivedCalls().Should().BeEmpty();
    }
}
