using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Wallow.Notifications.Application.Channels.Sms.Interfaces;
using Wallow.Notifications.Domain.Channels.Sms.Entities;
using Wallow.Notifications.Domain.Delivery;
using Wallow.Notifications.Infrastructure.Persistence;
using Wallow.Notifications.Infrastructure.Services;
using Wallow.Shared.Contracts.Identity.Events;
using Wallow.Tests.Common.Factories;
using Wallow.Tests.Common.Helpers;
using Wolverine;
using Wolverine.Tracking;

namespace Wallow.Api.Tests.Integration;

[Collection(nameof(ApiIntegrationTestCollection))]
[Trait("Category", "Integration")]
public sealed class NotificationDeliveryTests(WallowApiFactory factory)
{
    [Fact]
    public async Task UserRegistered_DisabledWelcomeIsSuppressedWithoutLegacyDelivery()
    {
        using IServiceScope scope = factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ISmsProvider>().Should().BeOfType<NullSmsProvider>(
            "the test must never contact an external SMS provider");

        UserRegisteredEvent message = new()
        {
            UserId = Guid.NewGuid(),
            TenantId = TestConstants.TestTenantId,
            Email = "welcome@example.com",
            FirstName = $"Welcome-{Guid.NewGuid():N}",
            LastName = "Probe",
            PhoneNumber = "+12025550100"
        };

        // The first registration event may also compile the Wolverine handlers.
        await factory.Services.TrackActivity()
            .Timeout(TimeSpan.FromSeconds(60))
            .ExecuteAndWaitAsync(async Task (IMessageContext context) => await context.PublishAsync(message,
                new DeliveryOptions().WithHeader("X-Tenant-Id", TestConstants.TestTenantId.ToString())));

        NotificationsDbContext db = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
        CancellationToken ct = TestContext.Current.CancellationToken;
        WelcomeSms sms = await db.WelcomeSms.SingleAsync(item => item.EventId == message.EventId, ct);
        sms.TenantId.Value.Should().Be(TestConstants.TestTenantId);
        sms.Status.Should().Be(DeliveryStatus.Suppressed);
        sms.Reason.Should().Be("sms-disabled");
        sms.Attempts.Should().Be(0);
        sms.ProtectedPayload.Should().BeNull();
        (await db.SmsMessages.AnyAsync(item => item.Body.Contains(message.FirstName), ct)).Should().BeFalse();
    }
}
