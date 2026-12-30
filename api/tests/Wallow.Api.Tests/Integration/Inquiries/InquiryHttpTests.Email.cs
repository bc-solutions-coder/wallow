using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Wallow.Inquiries.Api.Contracts;
using Wallow.Notifications.Api.Contracts.Preferences;
using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Notifications.Application.Channels.Email.Interfaces;
using Wallow.Notifications.Application.EventHandlers;
using Wallow.Notifications.Domain.Channels.Email.Enums;
using Wallow.Notifications.Domain.Preferences;
using Wallow.Notifications.Infrastructure.Persistence;
using Wallow.Shared.Contracts.Inquiries.Events;
using Wallow.Shared.Contracts.Notifications.Email;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;
using Wolverine.Runtime;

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

        InquiryCommentAddedEvent comment = new()
        {
            TenantId = tenant,
            SubmitterUserId = linked ? user : null,
            SubmitterEmail = $"{user}@test.com",
            SubmitterName = "Submitter",
            AuthorId = Guid.NewGuid().ToString(),
            AuthorName = "Agent",
            InquiryId = Guid.NewGuid(),
            InquiryCommentId = Guid.NewGuid(),
            InquirySubject = "Question",
            CommentContent = "Reply",
            IsInternal = internalComment
        };

        using IServiceScope scope = factory.Services.CreateScope();
        IServiceProvider services = scope.ServiceProvider;
        using IDisposable tenantScope = services.GetRequiredService<ITenantContextFactory>().CreateScope(TenantId.Create(tenant));
        NotificationsDbContext db = services.GetRequiredService<NotificationsDbContext>();
        (await db.ChannelPreferences.IgnoreQueryFilters()
            .Where(row => row.TenantId == TenantId.Create(preferenceTenant) && row.UserId == user &&
                row.ChannelType == ChannelType.Email && row.NotificationType == type)
            .Select(row => row.IsEnabled).SingleAsync(ct)).Should().Be(enabled);

        IEmailService provider = Substitute.For<IEmailService>();
        EmailDeliveryService delivery = ActivatorUtilities.CreateInstance<EmailDeliveryService>(services, provider);
        await InquiryCommentAddedNotificationHandler.Handle(comment, services.GetRequiredService<ITenantContext>(),
            services.GetRequiredService<IEmailTemplateService>(), delivery, ct);

        provider.ReceivedCalls().Should().HaveCount(expected);
        await provider.Received(expected).SendAsync(comment.SubmitterEmail, Arg.Is<string?>(value => value == null), "New Comment on Your Inquiry",
            Arg.Any<string>(), Arg.Any<CancellationToken>());
        EmailStatus[] statuses = await db.EmailMessages.Where(row => row.To.Value == comment.SubmitterEmail)
            .Select(row => row.Status).ToArrayAsync(ct);
        statuses.Should().Equal(Enumerable.Repeat(EmailStatus.Sent, expected));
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
