using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Wallow.Notifications.Domain.Channels.Email.Entities;
using Wallow.Notifications.Domain.Channels.Email.Enums;
using Wallow.Notifications.Domain.Channels.Email.ValueObjects;
using Wallow.Notifications.Infrastructure.Persistence.Repositories;

namespace Wallow.Notifications.Tests.Infrastructure.Persistence;

public sealed class EmailMessageRepositoryTests : RepositoryTestBase
{
    private readonly EmailMessageRepository _repository;
    private readonly IDataProtectionProvider _keys = new EphemeralDataProtectionProvider();

    public EmailMessageRepositoryTests()
    {
        _repository = new EmailMessageRepository(Context, _keys);
    }

    [Fact]
    public async Task DirectMessageProtectsEveryFieldAndRemovesTheSnapshotAfterRetry()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        _repository.Add(CreateEmailMessage(EmailStatus.Failed));
        await _repository.SaveChangesAsync(ct);
        Context.ChangeTracker.Clear();
        EmailMessage stored = await Context.EmailMessages.AsTracking().SingleAsync(ct);
        stored.To.Should().BeNull();
        stored.From.Should().BeNull();
        stored.Content.Subject.Should().NotContain("Subject");
        stored.Content.Body.Should().NotContain("Body");
        stored.ProtectedRecipient.Should().NotBeNullOrEmpty().And.NotContain("@");
        LegacyMail.Read(stored, _keys).Should().Be(new LegacyMail("to@example.com", "from@example.com", "Subject", "Body"));
        stored.MarkAsSent(TimeProvider.System);
        await _repository.SaveChangesAsync(ct);
        (await Context.EmailMessages.SingleAsync(ct)).ProtectedRecipient.Should().BeNull();
    }

    private EmailMessage CreateEmailMessage(EmailStatus? status = null)
    {
        EmailMessage message = EmailMessage.Create(
            TestTenantId,
            EmailAddress.Create("to@example.com"),
            EmailAddress.Create("from@example.com"),
            EmailContent.Create("Subject", "Body"),
            TimeProvider.System);
        message.ClearDomainEvents();

        if (status == EmailStatus.Failed)
        {
            message.MarkAsFailed("test failure", TimeProvider.System);
            message.ClearDomainEvents();
        }
        else if (status == EmailStatus.Sent)
        {
            message.MarkAsSent(TimeProvider.System);
            message.ClearDomainEvents();
        }

        return message;
    }

    [Fact]
    public async Task Add_PersistsEmailMessage()
    {
        EmailMessage message = CreateEmailMessage();

        _repository.Add(message);
        await Context.SaveChangesAsync(TestContext.Current.CancellationToken);

        EmailMessage? result = await Context.EmailMessages.FindAsync(new object?[] { message.Id }, TestContext.Current.CancellationToken);
        result.Should().NotBeNull();
        result!.Status.Should().Be(EmailStatus.Pending);
    }

    [Fact]
    public async Task GetPendingAsync_ReturnsOnlyPendingMessages()
    {
        _repository.Add(CreateEmailMessage());
        _repository.Add(CreateEmailMessage());
        _repository.Add(CreateEmailMessage(status: EmailStatus.Sent));
        _repository.Add(CreateEmailMessage(status: EmailStatus.Failed));
        await Context.SaveChangesAsync(TestContext.Current.CancellationToken);

        IReadOnlyList<EmailMessage> result = await _repository.GetPendingAsync(10, TestContext.Current.CancellationToken);

        result.Should().HaveCount(2);
        result.Should().OnlyContain(m => m.Status == EmailStatus.Pending);
    }

    [Fact]
    public async Task GetPendingAsync_RespectsLimit()
    {
        for (int i = 0; i < 5; i++)
        {
            _repository.Add(CreateEmailMessage());
        }

        await Context.SaveChangesAsync(TestContext.Current.CancellationToken);

        IReadOnlyList<EmailMessage> result = await _repository.GetPendingAsync(3, TestContext.Current.CancellationToken);

        result.Should().HaveCount(3);
    }

    [Fact]
    public async Task GetPendingAsync_WhenNoPending_ReturnsEmpty()
    {
        _repository.Add(CreateEmailMessage(status: EmailStatus.Sent));
        await Context.SaveChangesAsync(TestContext.Current.CancellationToken);

        IReadOnlyList<EmailMessage> result = await _repository.GetPendingAsync(10, TestContext.Current.CancellationToken);

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task GetFailedRetryableAsync_ReturnsFailedUnderMaxRetries()
    {
        EmailMessage failed = CreateEmailMessage(status: EmailStatus.Failed);
        _repository.Add(failed);
        _repository.Add(CreateEmailMessage());
        _repository.Add(CreateEmailMessage(status: EmailStatus.Sent));
        await Context.SaveChangesAsync(TestContext.Current.CancellationToken);

        IReadOnlyList<EmailMessage> result = await _repository.GetFailedRetryableAsync(maxRetries: 3, limit: 10, cancellationToken: TestContext.Current.CancellationToken);

        result.Should().HaveCount(1);
        result[0].Status.Should().Be(EmailStatus.Failed);
    }

    [Fact]
    public async Task GetFailedRetryableAsync_ExcludesMessagesAtMaxRetries()
    {
        EmailMessage message = CreateEmailMessage();

        message.MarkAsFailed("fail1", TimeProvider.System);
        message.MarkAsFailed("fail2", TimeProvider.System);
        message.MarkAsFailed("fail3", TimeProvider.System);
        message.ClearDomainEvents();
        _repository.Add(message);
        await Context.SaveChangesAsync(TestContext.Current.CancellationToken);

        IReadOnlyList<EmailMessage> result = await _repository.GetFailedRetryableAsync(maxRetries: 3, limit: 10, cancellationToken: TestContext.Current.CancellationToken);

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task GetFailedRetryableAsync_RespectsLimit()
    {
        for (int i = 0; i < 5; i++)
        {
            _repository.Add(CreateEmailMessage(status: EmailStatus.Failed));
        }

        await Context.SaveChangesAsync(TestContext.Current.CancellationToken);

        IReadOnlyList<EmailMessage> result = await _repository.GetFailedRetryableAsync(maxRetries: 3, limit: 2, cancellationToken: TestContext.Current.CancellationToken);

        result.Should().HaveCount(2);
    }

    [Fact]
    public async Task SaveChangesAsync_PersistsChanges()
    {
        EmailMessage message = CreateEmailMessage();
        _repository.Add(message);

        await _repository.SaveChangesAsync(TestContext.Current.CancellationToken);

        EmailMessage? result = await Context.EmailMessages.FindAsync(new object?[] { message.Id }, TestContext.Current.CancellationToken);
        result.Should().NotBeNull();
    }
}
