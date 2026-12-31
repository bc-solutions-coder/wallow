using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Wallow.Inquiries.Api.Contracts;
using Wallow.Inquiries.Domain.Entities;
using Wallow.Inquiries.Infrastructure.Persistence;
using Wallow.Notifications.Api.Contracts.Preferences;
using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Notifications.Domain.Channels.Email.Enums;
using Wallow.Notifications.Domain.Preferences;
using Wallow.Notifications.Infrastructure.Delivery;
using Wallow.Notifications.Infrastructure.Persistence;
using Wallow.Shared.Contracts.Inquiries.Events;
using Wallow.Shared.Contracts.Notifications.Email;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;
using Wolverine;
using Wolverine.Runtime;
using Wolverine.Tracking;

namespace Wallow.Api.Tests.Integration.Inquiries;

public sealed partial class InquiryHttpTests
{
    [Theory]
    [InlineData("*", false, false, true, false, 0)]
    [InlineData("InquiryComment", false, false, true, false, 0)]
    [InlineData("InquiryComment", false, true, true, false, 1)]
    [InlineData("InquiryComment", true, false, true, false, 1)]
    [InlineData("InquiryComment", true, false, true, true, 0)]
    [InlineData("*", false, false, false, false, 1)]
    [Trait("Category", "CrossTenant")]
    public async Task ReplyEmailChecksTheLinkedUsersStoredSettings(
        string type, bool enabled, bool otherTenant, bool linked, bool internalComment, int expected)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid user = Guid.NewGuid();
        Guid tenant = Guid.NewGuid();
        Guid preferenceTenant = otherTenant ? Guid.NewGuid() : tenant;
        using HttpClient client = Client(preferenceTenant, user, "user");
        // A type opt-in cannot override a global mute. A later edit to a type must take effect.
        using HttpResponseMessage initial = await client.PutAsJsonAsync("/v1/notification-settings/type",
            new SetNotificationTypeEnabledRequest(ChannelType.Email, "InquiryComment", !enabled), ct);
        initial.EnsureSuccessStatusCode();
        using HttpResponseMessage response = type == "*"
            ? await client.PutAsJsonAsync("/v1/notification-settings/channel", new SetChannelEnabledRequest(ChannelType.Email, enabled), ct)
            : await client.PutAsJsonAsync("/v1/notification-settings/type", new SetNotificationTypeEnabledRequest(ChannelType.Email, type, enabled), ct);
        response.EnsureSuccessStatusCode();

        // Use a real comment and durable consumers. The queue records each outcome
        // while dispatch stays paused so no provider is needed for this policy test.
        await using WebApplicationFactory<Program> host = factory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services => services.Configure<ManagedEmailOptions>(options =>
            {
                options.EnqueueEnabled = true;
                options.DispatchEnabled = false;
                options.Routes.Add(new EmailRoute
                {
                    TenantId = tenant,
                    Enabled = true,
                    Purpose = InquiryCommentEmail.Purpose,
                    SenderProfile = InquiryCommentEmail.SenderProfile,
                    Policy = linked ? EmailPolicy.Preference : EmailPolicy.Guest,
                    NotificationType = linked ? "InquiryComment" : null,
                    Origin = "https://unused.invalid",
                    ConfigurationKey = "test",
                    Tag = "mail",
                    Username = "worker",
                    Password = "placeholder",
                    Revision = "test"
                });
            })));
        using IServiceScope scope = host.Services.CreateScope();
        IServiceProvider services = scope.ServiceProvider;
        using IDisposable tenantScope = services.GetRequiredService<ITenantContextFactory>().CreateScope(TenantId.Create(tenant));
        InquiriesDbContext inquiries = services.GetRequiredService<InquiriesDbContext>();
        Inquiry parent = Inquiry.Create("Submitter", $"{user}@test.com", "555-0100", null, linked ? user.ToString() : null,
            "Question", "Flexible", "April", "Question", "127.0.0.1", TimeProvider.System);
        inquiries.Add(parent);
        await inquiries.SaveChangesAsync(ct);
        NotificationsDbContext db = services.GetRequiredService<NotificationsDbContext>();
        (await db.ChannelPreferences.IgnoreQueryFilters()
            .Where(row => row.TenantId == TenantId.Create(preferenceTenant) && row.UserId == user &&
                row.ChannelType == ChannelType.Email && row.NotificationType == type)
            .Select(row => row.IsEnabled).SingleAsync(ct)).Should().Be(enabled);

        using HttpClient staff = Client(tenant, Guid.NewGuid(), "admin", host);
        await host.Services.TrackActivity().Timeout(TimeSpan.FromSeconds(60))
            .ExecuteAndWaitAsync(async Task (IMessageContext _) =>
            {
                using HttpResponseMessage reply = await staff.PostAsJsonAsync(
                    $"{Root}/{parent.Id.Value}/comments", new AddInquiryCommentRequest("Reply", internalComment), ct);
                reply.EnsureSuccessStatusCode();
            });

        Guid source = await inquiries.Notices.Where(n => n.InquiryId == parent.Id).Select(n => n.Id).SingleAsync(ct);
        EmailStatus[] statuses = await (from operation in db.EmailOperations
                                       join row in db.EmailMessages on (Guid?)operation.Id equals row.OperationId
                                       where operation.SourceId == source
                                       select row.Status).ToArrayAsync(ct);
        if (internalComment)
        {
            statuses.Should().BeEmpty();
            (await db.EmailOperations.AnyAsync(o => o.SourceId == source, ct)).Should().BeFalse();
        }
        else
        {
            statuses.Should().Equal(expected == 1 ? EmailStatus.Pending : EmailStatus.Suppressed);
        }
    }

    [Fact]
    public async Task CommentsWithoutNotificationsDoNotScheduleOrSendMail()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        IEmailService provider = Substitute.For<IEmailService>();
        using WebApplicationFactory<Program> host = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("FeatureManagement:Modules.Notifications", "false");
            builder.ConfigureTestServices(services => services.AddSingleton(provider));
        });
        Guid user = Guid.NewGuid();
        Guid tenant = Guid.NewGuid();
        using HttpClient client = host.CreateClient();
        client.DefaultRequestHeaders.Add("Authorization", "Bearer test-token");
        client.DefaultRequestHeaders.Add("X-Test-Tenant-Id", tenant.ToString());
        client.DefaultRequestHeaders.Add("X-Test-User-Id", user.ToString());
        client.DefaultRequestHeaders.Add("X-Test-Roles", "admin");
        Guid inquiry = await SubmitAsync(client, user, ct);
        client.DefaultRequestHeaders.Remove("X-Test-User-Id");
        client.DefaultRequestHeaders.Add("X-Test-User-Id", Guid.NewGuid().ToString());
        using HttpResponseMessage response = await client.PostAsJsonAsync($"{Root}/{inquiry}/comments",
            new AddInquiryCommentRequest("Reply", false), ct);
        response.EnsureSuccessStatusCode();

        WolverineRuntime runtime = (WolverineRuntime)host.Services.GetRequiredService<IWolverineRuntime>();
        runtime.Handlers.AllChains().Should().NotContain(chain => chain.MessageType == typeof(InquiryCommentAddedEvent));

        using IServiceScope scope = factory.Services.CreateScope();
        NotificationsDbContext db = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
        (await db.EmailMessages.IgnoreQueryFilters().AnyAsync(row => row.TenantId == TenantId.Create(tenant), ct))
            .Should().BeFalse();
        provider.ReceivedCalls().Should().BeEmpty();
    }
}
