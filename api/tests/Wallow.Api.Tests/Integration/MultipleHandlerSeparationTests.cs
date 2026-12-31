using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Wallow.Inquiries.Api.Contracts;
using Wallow.Inquiries.Domain.Entities;
using Wallow.Inquiries.Domain.Identity;
using Wallow.Inquiries.Infrastructure.Persistence;
using Wallow.Notifications.Application.Channels.InApp.Interfaces;
using Wallow.Notifications.Domain.Channels.InApp.Entities;
using Wallow.Notifications.Infrastructure.Delivery;
using Wallow.Shared.Contracts.Identity.Events;
using Wallow.Shared.Contracts.Inquiries.Events;
using Wallow.Shared.Kernel.Pagination;
using Wallow.Tests.Common.Factories;
using Wallow.Tests.Common.Helpers;
using Wolverine;
using Wolverine.Tracking;

namespace Wallow.Api.Tests.Integration;

/// <summary>
/// Checks that retrying a poisoned email handler leaves sibling handlers with one execution each.
/// Uses tracked envelope destinations plus inquiry/notification state where available.
/// </summary>
[Collection(nameof(ApiIntegrationTestCollection))]
[Trait("Category", "Integration")]
public sealed class MultipleHandlerSeparationTests(WallowApiFactory factory)
{
    /// <summary>
    /// Invalid recipient used to fail email delivery validation.
    /// </summary>
    private const string PoisonedRecipient = "separation-probe-not-an-email";

    private static readonly TimeSpan _trackingTimeout = TimeSpan.FromSeconds(60);

    [Fact]
    public async Task EmailVerified_LinksTheInquiry_WhenTheNotificationsSiblingFails()
    {
        // The inquiry accepts this address, while email validation rejects it.
        Guid userId = Guid.NewGuid();
        string email = $"{PoisonedRecipient}-{Guid.NewGuid():N}";

        InquiryId inquiryId = await SeedUnlinkedInquiryAsync(email);

        ITrackedSession session = await PublishAndWaitAsync(new EmailVerifiedEvent
        {
            UserId = userId,
            TenantId = TestConstants.TestTenantId,
            Email = email,
            FirstName = "Separation",
            LastName = "Probe"
        });

        AssertHandlersRanIndependently<EmailVerifiedEvent>(session, handlerCount: 2);

        using IServiceScope scope = factory.Services.CreateScope();
        InquiriesDbContext db = scope.ServiceProvider.GetRequiredService<InquiriesDbContext>();
        Inquiry? linked = await db.Inquiries.SingleOrDefaultAsync(row => row.Id == inquiryId, TestContext.Current.CancellationToken);

        linked.Should().NotBeNull();
        linked!.SubmitterId.Should().Be(
            userId.ToString(),
            "the Inquiries link-up committed before the Notifications welcome email failed, and a " +
            "failure in another module must not roll it back or replay it");
    }

    [Fact]
    public async Task InquirySubmitted_WritesOneAdminNotification_WhenTheEmailSiblingFails()
    {
        Guid adminUserId = Guid.NewGuid();
        using WebApplicationFactory<Program> host = InquiryHost(adminUserId);
        using HttpClient client = InquiryClient(host, Guid.NewGuid());

        ITrackedSession session = await TrackInquiryRequestAsync(host, async () => await SubmitAsync(client));

        AssertHandlersRanIndependently<InquirySubmittedEvent>(session, handlerCount: 3);
        await AssertNotificationCountAsync(adminUserId, expected: 1);
    }

    [Fact]
    public async Task InquiryCommentAdded_WritesOneSubmitterNotification_WhenTheEmailSiblingFails()
    {
        Guid submitterUserId = Guid.NewGuid();
        using WebApplicationFactory<Program> host = InquiryHost();
        using HttpClient submitter = InquiryClient(host, submitterUserId);
        using HttpClient staff = InquiryClient(host, Guid.NewGuid());
        Guid inquiryId = await SubmitAsync(submitter);

        ITrackedSession session = await TrackInquiryRequestAsync(host, async () =>
        {
            using HttpResponseMessage reply = await staff.PostAsJsonAsync($"/v1/inquiries/{inquiryId}/comments",
                new AddInquiryCommentRequest("Probing multiple handler separation.", false), TestContext.Current.CancellationToken);
            reply.EnsureSuccessStatusCode();
        });

        AssertHandlersRanIndependently<InquiryCommentAddedEvent>(session, handlerCount: 3);
        await AssertNotificationCountAsync(submitterUserId, expected: 1);
    }

    [Fact]
    public async Task InquiryStatusChanged_QuarantinesUnverifiedMail_WithoutRetryingSse()
    {
        // An unverified transition must never reach a stream. The HTTP journey verifies genuine reader delivery.
        ITrackedSession session = await PublishAndWaitAsync(new InquiryStatusChangedEvent
        {
            InquiryId = Guid.NewGuid(),
            OldStatus = "New",
            NewStatus = "Reviewed",
            ChangedAt = DateTime.UtcNow,
            SubmitterEmail = PoisonedRecipient
        });

        AssertHandlersRanIndependently<InquiryStatusChangedEvent>(session, handlerCount: 2);
    }

    [Fact]
    public async Task ReplayingSubmissionAcrossScopesPersistsOneRowPerRecipient()
    {
        Guid first = Guid.NewGuid();
        Guid second = Guid.NewGuid();
        using WebApplicationFactory<Program> host = InquiryHost(first, second);
        using HttpClient client = InquiryClient(host, Guid.NewGuid());
        ITrackedSession initial = await TrackInquiryRequestAsync(host, async () => await SubmitAsync(client));
        InquirySubmittedEvent submission = RecordsOf<InquirySubmittedEvent>(initial.MessageSucceeded)
            .Select(e => (InquirySubmittedEvent)e.Message!).First();

        await host.Services.TrackActivity().DoNotAssertOnExceptionsDetected().Timeout(_trackingTimeout)
            .ExecuteAndWaitAsync(async Task (IMessageContext context) => await context.PublishAsync(submission,
                new DeliveryOptions().WithHeader("X-Tenant-Id", submission.TenantId.ToString())));
        await AssertNotificationCountAsync(first, expected: 1);
        await AssertNotificationCountAsync(second, expected: 1);
    }

    private WebApplicationFactory<Program> InquiryHost(params Guid[] admins) =>
        factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Inquiries:AdminEmail", "admin@example.org");
            for (int i = 0; i < admins.Length; i++)
            {
                builder.UseSetting($"Inquiries:AdminUserIds:{i}", admins[i].ToString());
            }
            // The missing route must fail only the email consumer of a real committed inquiry.
            builder.ConfigureTestServices(services => services.Configure<ManagedEmailOptions>(options =>
            {
                options.EnqueueEnabled = true;
                options.DispatchEnabled = false;
                options.Routes.Clear();
            }));
        });

    private static HttpClient InquiryClient(WebApplicationFactory<Program> host, Guid user)
    {
        HttpClient client = host.CreateClient();
        client.DefaultRequestHeaders.Add("Authorization", "Bearer test-token");
        client.DefaultRequestHeaders.Add("X-Test-User-Id", user.ToString());
        client.DefaultRequestHeaders.Add("X-Test-Tenant-Id", TestConstants.TestTenantId.ToString());
        client.DefaultRequestHeaders.Add("X-Test-Roles", "admin");
        return client;
    }

    private static async Task<Guid> SubmitAsync(HttpClient client)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using HttpResponseMessage created = await client.PostAsJsonAsync("/v1/inquiries",
            new SubmitInquiryRequest("Probe", "probe@example.org", "555-0100", null, "Web", "Flexible", "April", "Inquiry"), ct);
        created.EnsureSuccessStatusCode();
        return (await created.Content.ReadFromJsonAsync<InquiryResponse>(ct))!.Id;
    }

    private static Task<ITrackedSession> TrackInquiryRequestAsync(WebApplicationFactory<Program> host, Func<Task> request) =>
        host.Services.TrackActivity().DoNotAssertOnExceptionsDetected().Timeout(_trackingTimeout)
            .ExecuteAndWaitAsync(async Task (IMessageContext _) => await request());

    private Task<ITrackedSession> PublishAndWaitAsync(object message) =>
        factory.Services.TrackActivity()

            // The poisoned handler is supposed to throw; tracking would otherwise rethrow it for us.
            .DoNotAssertOnExceptionsDetected()
            .Timeout(_trackingTimeout)
            .PublishMessageAndWaitAsync(message, null);

    /// <summary>
    /// Checks one dead-lettered destination, distinct successful destinations and execution counts.
    /// </summary>
    private static void AssertHandlersRanIndependently<TMessage>(ITrackedSession session, int handlerCount)
    {
        // Inspect the terminal dead-letter outcome.
        EnvelopeRecord[] deadLettered = RecordsOf<TMessage>(session.MovedToErrorQueue);

        deadLettered.Should().HaveCount(
            1,
            "the poisoned recipient must break exactly one handler — no failure at all and this " +
            "test proves nothing about the siblings, more than one and it is not measuring " +
            "isolation any more");

        Uri poisonedQueue = QueueOf(deadLettered[0]);

        EnvelopeRecord[] succeeded = RecordsOf<TMessage>(session.MessageSucceeded);

        succeeded.Should().HaveCount(
            handlerCount - 1,
            "every other handler for this message must succeed exactly once: under the old " +
            "ClassicCombineIntoOneLogicalHandler they shared the failing handler's single envelope, " +
            "so a sibling ordered before the failure ran twice and one ordered after it never ran " +
            "at all");

        Uri[] succeededQueues = [.. succeeded.Select(QueueOf)];

        succeededQueues.Should().OnlyHaveUniqueItems(
            "Separated gives each handler its own local:// queue, so no two successes may share one");

        succeededQueues.Should().NotContain(
            poisonedQueue,
            "a handler sharing the poisoned handler's queue shares its retry loop, which is the " +
            "duplicated side effect this setting exists to prevent");

        // Count executions to distinguish handler retries from transport deliveries.
        ILookup<bool, EnvelopeRecord> executions =
            RecordsOf<TMessage>(session.Executed).ToLookup(record => QueueOf(record) == poisonedQueue);

        executions[true].Should().HaveCountGreaterThan(
            1,
            "the poisoned handler is the one that must be retried");

        executions[false].Should().HaveCount(
            handlerCount - 1,
            "each healthy handler must execute the message exactly once — the poisoned " +
            "handler's retry must not put it back in front of any of them");
    }

    /// <summary>
    /// Returns the tracked envelope destination or fails if it is missing.
    /// </summary>
    private static Uri QueueOf(EnvelopeRecord record) =>
        record.Envelope?.Destination
        ?? throw new InvalidOperationException(
            "A tracked envelope record for a published message must carry a routed envelope.");

    private static EnvelopeRecord[] RecordsOf<TMessage>(RecordCollection collection) =>
        [.. collection.RecordsInOrder().Where(record => record.Message is TMessage)];

    private async Task<InquiryId> SeedUnlinkedInquiryAsync(string email)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        InquiriesDbContext db = scope.ServiceProvider.GetRequiredService<InquiriesDbContext>();
        TimeProvider timeProvider = scope.ServiceProvider.GetRequiredService<TimeProvider>();

        Inquiry inquiry = Inquiry.Create(
            name: "Separation Probe",
            email: email,
            phone: "555-0100",
            company: null,
            submitterId: null,
            projectType: "Separation Probe",
            budgetRange: "Unknown",
            timeline: "Unknown",
            message: "Probing multiple handler separation.",
            submitterIpAddress: "127.0.0.1",
            timeProvider: timeProvider);

        db.Inquiries.Add(inquiry);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        return inquiry.Id;
    }

    private async Task AssertNotificationCountAsync(Guid userId, int expected)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        INotificationRepository repository = scope.ServiceProvider.GetRequiredService<INotificationRepository>();

        PagedResult<Notification> notifications = await repository.GetByUserIdPagedAsync(
            userId, page: 1, pageSize: 50);

        notifications.Items.Should().OnlyContain(item => item.TenantId.Value == TestConstants.TestTenantId);
        notifications.Items.Should().HaveCount(
            expected,
            "the in-app handler owns its own retry loop now, so the email handler failing and " +
            "retrying beside it must not write the notification a second time");
    }
}
