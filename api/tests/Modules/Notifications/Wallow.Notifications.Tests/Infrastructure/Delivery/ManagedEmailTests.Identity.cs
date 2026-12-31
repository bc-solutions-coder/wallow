using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Notifications.Domain.Channels.Email.Enums;
using Wallow.Notifications.Infrastructure.Delivery;
using Wallow.Notifications.Infrastructure.Persistence;
using Wallow.Notifications.Tests.EventHandlers;
using Wallow.Shared.Contracts.Identity;

namespace Wallow.Notifications.Tests.Infrastructure.Delivery;

public sealed partial class ManagedEmailTests
{
    private IdentityMailCase ConfigureIdentity(string purpose)
    {
        IdentityMailCase example = IdentityMailCase.All(_route.TenantId, _clock.Now)
            .Single(item => item.Receipt.Purpose == purpose);
        IdentityMailReceipt receipt = example.Receipt;
        _identity.FindAsync(receipt.OperationId, Arg.Any<CancellationToken>()).Returns(receipt);
        _settings.IdentityEnabled = true;
        _route.Purpose = purpose;
        _route.Policy = IdentityMail.Policy(receipt);
        _route.SenderProfile = IdentityMail.Sender;
        _route.NotificationType = _route.Policy == EmailPolicy.Preference ? purpose : null;
        if (receipt.TenantId is null)
        {
            _settings.Routes.Clear();
            _route.TenantId = Guid.Empty;
            _settings.PlatformRoutes.Add(_route);
        }
        return example;
    }

    [Fact]
    public async Task IdentityBatch_FreezesTheCompleteAudienceAndNeverRepeatsTheSuccess()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        IdentityMailCase example = ConfigureIdentity("AccessRequested");
        ManagedEmail request = IdentityMail.Create(example.Receipt);
        (await SubmitAsync(request with { Destinations = [request.Destinations[0]] })).Status.Should().Be(SubmissionStatus.Invalid);
        (await SubmitAsync(request with { Html = "injected" })).Status.Should().Be(SubmissionStatus.Invalid);
        (await SubmitAsync(request with { ExpiresAt = request.ExpiresAt!.Value.AddHours(-1) })).Status.Should().Be(SubmissionStatus.Invalid);
        (await SubmitAsync(request)).Destinations.Should().HaveCount(2);
        _transport.FailRecipient = "Other@example.org";
        EmailDispatchWorker worker = _services.GetServices<IHostedService>().OfType<EmailDispatchWorker>().Single();
        await worker.RunOnceAsync(ct);
        EmailSubmission replay = await SubmitAsync(request);
        replay.Status.Should().Be(SubmissionStatus.Duplicate);
        replay.Destinations.Should().BeEquivalentTo([EmailStatus.Accepted, EmailStatus.Failed]);
        await worker.RunOnceAsync(ct);
        _transport.Sent.Should().HaveCount(2);
        _transport.Sent.Should().ContainSingle(s => s.Contains("Other@example.org"));
    }

    [Fact]
    public async Task UntrustedPolicyAndUserCannotOverrideTheReceipt()
    {
        IdentityMailCase example = ConfigureIdentity("OrganizationCreated");
        ManagedEmail valid = IdentityMail.Create(example.Receipt);
        (await SubmitAsync(valid with { Policy = EmailPolicy.Required, NotificationType = null })).Status.Should().Be(SubmissionStatus.Invalid);
        (await SubmitAsync(valid with { Destinations = [new EmailDestination(valid.Destinations.Single().Mailbox)] })).Status.Should().Be(SubmissionStatus.Invalid);
    }

    [Theory]
    [InlineData("OtpCodeRequested", EmailStatus.Suppressed)]
    [InlineData("PasswordResetRequested", EmailStatus.Blocked)]
    public async Task InvalidatedOrUnrenderablePlatformMail_NeverReachesTransport(string purpose, EmailStatus expected)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        IdentityMailCase example = ConfigureIdentity(purpose);
        await using AsyncServiceScope scope = _services.CreateAsyncScope();
        await example.Receive(scope.ServiceProvider.GetRequiredService<IIdentityMailDelivery>(), ct);
        if (purpose == "OtpCodeRequested")
        {
            _identity.FindAsync(example.Receipt.OperationId, Arg.Any<CancellationToken>()).Returns((IdentityMailReceipt?)null);
        }
        await _services.GetServices<IHostedService>().OfType<EmailDispatchWorker>().Single().RunOnceAsync(ct);
        NotificationsDbContext db = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
        (await db.PlatformEmails.SingleAsync(ct)).Status.Should().Be(expected);
        (await db.EmailMessages.IgnoreQueryFilters().AnyAsync(ct)).Should().BeFalse();
        _transport.Sent.Should().BeEmpty();
    }

    [Fact]
    public async Task IdentityPurposes_CannotBeClaimedByAnotherSender()
    {
        foreach (IdentityMailCase example in IdentityMailCase.All(_route.TenantId, _clock.Now))
        {
            _route.Purpose = example.Receipt.Purpose;
            (await SubmitAsync(_request with { Purpose = _route.Purpose })).Status.Should().Be(SubmissionStatus.Invalid);
        }
    }

    [Fact]
    public async Task ImmediateSharedProfile_IsNeverAcceptedByTheRetryingQueue()
    {
        _route.Purpose = "SharedEmail";
        _route.Policy = EmailPolicy.Required;
        _route.SenderProfile = "default";
        (await SubmitAsync(_request with { Purpose = _route.Purpose, SenderProfile = "default", Policy = EmailPolicy.Required }))
            .Status.Should().Be(SubmissionStatus.Invalid);
    }
}
