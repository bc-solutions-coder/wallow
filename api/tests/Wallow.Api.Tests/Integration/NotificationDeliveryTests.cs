using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Wallow.Notifications.Application.Channels.Sms.Interfaces;
using Wallow.Notifications.Domain.Channels.Sms.Entities;
using Wallow.Notifications.Domain.Channels.Sms.Enums;
using Wallow.Notifications.Infrastructure.Persistence;
using Wallow.Notifications.Infrastructure.Services;
using Wallow.Shared.Contracts.Identity.Events;
using Wallow.Shared.Kernel.MultiTenancy;
using Wallow.Tests.Common.Factories;
using Wallow.Tests.Common.Helpers;
using Wolverine.Tracking;

namespace Wallow.Api.Tests.Integration;

[Collection(nameof(ApiIntegrationTestCollection))]
[Trait("Category", "Integration")]
public sealed class NotificationDeliveryTests(WallowApiFactory factory)
{
    [Fact]
    public async Task UserRegistered_PersistsOneWelcomeSmsForTheCurrentTenant()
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
            .PublishMessageAndWaitAsync(message, null);

        using IDisposable binding = (await scope.ServiceProvider.GetRequiredService<IWorkerTenantScope>()
            .BindAsync(TestConstants.TestTenantId, null, TestContext.Current.CancellationToken))();
        NotificationsDbContext db = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
        SmsMessage sms = await db.SmsMessages.SingleAsync(
            item => item.Body.Contains(message.FirstName), TestContext.Current.CancellationToken);
        sms.TenantId.Value.Should().Be(TestConstants.TestTenantId);
        sms.To.Value.Should().Be(message.PhoneNumber);
        sms.Status.Should().Be(SmsStatus.Sent);
    }
}
