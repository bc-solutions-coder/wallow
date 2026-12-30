using Wallow.Notifications.Domain.Channels.InApp.Entities;
using Wallow.Notifications.Domain.Channels.InApp.Identity;
using Wallow.Notifications.Domain.Enums;
using Wallow.Notifications.Infrastructure.Persistence.Repositories;
using Wallow.Shared.Kernel.Pagination;

namespace Wallow.Notifications.Tests.Infrastructure.Persistence;

public sealed class NotificationRepositoryTests : RepositoryTestBase
{
    private readonly NotificationRepository _repository;

    public NotificationRepositoryTests()
    {
        _repository = new NotificationRepository(Context);
    }

    private Notification CreateNotification(
        Guid? userId = null,
        NotificationType type = NotificationType.SystemAlert,
        string title = "Test Title",
        string message = "Test Message",
        bool isRead = false,
        bool isArchived = false,
        DateTime? expiresAt = null)
    {
        Notification notification = Notification.Create(
            TestTenantId,
            userId ?? Guid.NewGuid(),
            type,
            title,
            message,
            TimeProvider.System,
            expiresAt: expiresAt);

        if (isRead)
        {
            notification.MarkAsRead(TimeProvider.System);
        }

        if (isArchived)
        {
            notification.Archive(TimeProvider.System);
        }

        notification.ClearDomainEvents();
        return notification;
    }

    [Fact]
    public async Task ReplayOfOneDeliveryKeepsASingleRow()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Notification notification = CreateNotification();

        (await _repository.TryInsertAsync(notification, ct)).Should().BeTrue();
        (await _repository.TryInsertAsync(notification, ct)).Should().BeFalse();
        (await _repository.GetUnreadCountAsync(notification.UserId, ct)).Should().Be(1);
    }

    [Fact]
    public async Task Add_And_GetByIdAsync_ReturnsNotification()
    {
        Notification notification = CreateNotification();

        _repository.Add(notification);
        await Context.SaveChangesAsync(TestContext.Current.CancellationToken);

        Notification? result = await _repository.GetByIdAsync(notification.Id, TestContext.Current.CancellationToken);

        result.Should().NotBeNull();
        result!.Title.Should().Be("Test Title");
        result.Message.Should().Be("Test Message");
    }

    [Fact]
    public async Task GetByIdAsync_WhenNotExists_ReturnsNull()
    {
        Notification? result = await _repository.GetByIdAsync(NotificationId.New(), TestContext.Current.CancellationToken);

        result.Should().BeNull();
    }

    [Fact]
    public async Task GetByUserIdPagedAsync_ReturnsOnlyUserNotifications()
    {
        Guid userId = Guid.NewGuid();
        _repository.Add(CreateNotification(userId: userId, title: "User1"));
        _repository.Add(CreateNotification(userId: userId, title: "User2"));
        _repository.Add(CreateNotification(userId: Guid.NewGuid(), title: "OtherUser"));
        await Context.SaveChangesAsync(TestContext.Current.CancellationToken);

        PagedResult<Notification> result = await _repository.GetByUserIdPagedAsync(userId, 1, 10, TestContext.Current.CancellationToken);

        result.Items.Should().HaveCount(2);
        result.TotalCount.Should().Be(2);
    }

    [Fact]
    public async Task GetByUserIdPagedAsync_ExcludesArchivedNotifications()
    {
        Guid userId = Guid.NewGuid();
        _repository.Add(CreateNotification(userId: userId, title: "Active"));
        _repository.Add(CreateNotification(userId: userId, isArchived: true));
        await Context.SaveChangesAsync(TestContext.Current.CancellationToken);

        PagedResult<Notification> result = await _repository.GetByUserIdPagedAsync(userId, 1, 10, TestContext.Current.CancellationToken);

        result.Items.Should().HaveCount(1);
        result.Items[0].Title.Should().Be("Active");
    }

    [Fact]
    public async Task GetByUserIdPagedAsync_ExcludesExpiredNotifications()
    {
        Guid userId = Guid.NewGuid();
        _repository.Add(CreateNotification(userId: userId, title: "NoExpiry"));
        _repository.Add(CreateNotification(userId: userId, title: "FutureExpiry", expiresAt: DateTime.UtcNow.AddDays(1)));
        _repository.Add(CreateNotification(userId: userId, title: "Expired", expiresAt: DateTime.UtcNow.AddDays(-1)));
        await Context.SaveChangesAsync(TestContext.Current.CancellationToken);

        PagedResult<Notification> result = await _repository.GetByUserIdPagedAsync(userId, 1, 10, TestContext.Current.CancellationToken);

        result.Items.Should().HaveCount(2);
        result.Items.Should().NotContain(n => n.Title == "Expired");
    }

    [Fact]
    public async Task GetByUserIdPagedAsync_RespectsPageSize()
    {
        Guid userId = Guid.NewGuid();
        for (int i = 0; i < 5; i++)
        {
            _repository.Add(CreateNotification(userId: userId, title: $"Notification {i}"));
        }

        await Context.SaveChangesAsync(TestContext.Current.CancellationToken);

        PagedResult<Notification> result = await _repository.GetByUserIdPagedAsync(userId, 1, 2, TestContext.Current.CancellationToken);

        result.Items.Should().HaveCount(2);
        result.TotalCount.Should().Be(5);
        result.PageSize.Should().Be(2);
    }

    [Fact]
    public async Task GetUnreadCountAsync_ReturnsCorrectCount()
    {
        Guid userId = Guid.NewGuid();
        _repository.Add(CreateNotification(userId: userId));
        _repository.Add(CreateNotification(userId: userId));
        _repository.Add(CreateNotification(userId: userId, isRead: true));
        await Context.SaveChangesAsync(TestContext.Current.CancellationToken);

        int count = await _repository.GetUnreadCountAsync(userId, TestContext.Current.CancellationToken);

        count.Should().Be(2);
    }

    [Fact]
    public async Task MarkAllAsReadAsync_MarksOnlyUnreadNotifications()
    {
        Guid userId = Guid.NewGuid();
        Notification unread = CreateNotification(userId: userId);
        Notification alreadyRead = CreateNotification(userId: userId, isRead: true);
        Notification otherUser = CreateNotification();
        _repository.Add(unread);
        _repository.Add(CreateNotification(userId: userId));
        _repository.Add(alreadyRead);
        _repository.Add(otherUser);
        await Context.SaveChangesAsync(TestContext.Current.CancellationToken);
        Context.ChangeTracker.Clear();

        DateTime readAt = DateTime.UtcNow.AddMinutes(1);
        await _repository.MarkAllAsReadAsync(userId, readAt, TestContext.Current.CancellationToken);

        (await _repository.GetUnreadCountAsync(userId, TestContext.Current.CancellationToken)).Should().Be(0);
        Notification? updated = await _repository.GetByIdAsync(unread.Id, TestContext.Current.CancellationToken);
        updated.Should().NotBeNull();
        updated!.ReadAt.Should().Be(readAt);
        updated.UpdatedAt.Should().Be(readAt);
        (await _repository.GetByIdAsync(alreadyRead.Id, TestContext.Current.CancellationToken))!.ReadAt.Should().Be(alreadyRead.ReadAt);
        (await _repository.GetUnreadCountAsync(otherUser.UserId, TestContext.Current.CancellationToken)).Should().Be(1);
    }

    [Fact]
    public async Task SaveChangesAsync_PersistsChanges()
    {
        Notification notification = CreateNotification();
        _repository.Add(notification);

        await _repository.SaveChangesAsync(TestContext.Current.CancellationToken);

        Notification? result = await _repository.GetByIdAsync(notification.Id, TestContext.Current.CancellationToken);
        result.Should().NotBeNull();
    }
}
