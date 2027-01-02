using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Wallow.Notifications.Application.EventHandlers;
using Wallow.Shared.Contracts.Inquiries.Events;
using Wallow.Shared.Contracts.Realtime;
using Wallow.Shared.Infrastructure.Core.Messaging;
using Wallow.Tests.Common.Factories;
using Wallow.Tests.Common.Helpers;
using Wolverine;
using Wolverine.Runtime;

namespace Wallow.Api.Tests.Integration.Inquiries;

[Collection(nameof(ApiIntegrationTestCollection))]
[Trait("Category", "Integration")]
public sealed class StoredDeliveryTests(WallowApiFactory factory)
{
    [Fact]
    public async Task CompatibleRecordsDeliverOnceAndConflictsReachTheDeadLetterQueue()
    {
        ISseDispatcher realtime = Substitute.For<ISseDispatcher>();
        await using WebApplicationFactory<Program> host = factory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services => services.AddSingleton(realtime)));
        IWolverineRuntime runtime = host.Services.GetRequiredService<IWolverineRuntime>();
        using IServiceScope scope = host.Services.CreateScope();
        IMessageBus bus = scope.ServiceProvider.GetRequiredService<IMessageBus>();
        string tenant = TestConstants.TestTenantId.ToString("D");
        string product = TestConstants.TestProductId.ToString("D");

        Envelope Fact(string? native, string? header)
        {
            InquirySubmittedEvent message = new()
            {
                InquiryId = Guid.NewGuid(), Name = "Queue", Email = "test@example.com", Phone = "555-0100",
                ProjectType = "Delivery", Message = "Replay", SubmittedAt = DateTime.UtcNow,
                AdminEmail = "admin@example.com"
            };
            Envelope item = bus.PreviewSubscriptions(message).Single(e =>
                e.Destination!.Host == typeof(InquirySubmittedSseHandler).FullName!.ToLowerInvariant());
            item.Source = runtime.Options.ServiceName;
            item.Status = EnvelopeStatus.Incoming;
            item.TenantId = native;
            if (header is not null)
            {
                item.Headers[TenantDelivery.TenantHeader] = header;
            }

            if (native is not null || header is not null)
            {
                item.Headers[TenantDelivery.ProductHeader] = product;
            }

            return item;
        }

        Envelope[] valid = [Fact(tenant, tenant), Fact(null, tenant), Fact(tenant, null)];
        Envelope impostor = Fact(tenant, tenant);
        impostor.Source = "foreign";
        Envelope[] denied =
        [
            Fact(null, null), Fact(Guid.NewGuid().ToString(), tenant), Fact(tenant, "malformed"),
            Fact(Guid.Empty.ToString(), null), impostor
        ];
        Envelope[] batch = [.. valid, .. denied];
        await runtime.Storage.Inbox.StoreIncomingAsync(batch);
        HashSet<Guid> ids = batch.Select(item => item.Id).ToHashSet();
        Envelope[] stored = [.. (await runtime.Storage.Admin.AllIncomingAsync()).Where(item => ids.Contains(item.Id))];
        stored.Should().HaveCount(batch.Length);
        await runtime.EnqueueDirectlyAsync(stored);

        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        deadline.CancelAfter(TimeSpan.FromMinutes(2));
        foreach (Envelope item in valid)
        {
            while (!await runtime.Storage.Inbox.IsHandledAsync(item, deadline.Token))
            {
                await Task.Delay(100, deadline.Token);
            }
        }

        foreach (Envelope item in denied)
        {
            while (await runtime.Storage.DeadLetters.DeadLetterEnvelopeByIdAsync(item.Id, null) is null)
            {
                await Task.Delay(100, deadline.Token);
            }
        }

        await realtime.Received(valid.Length).SendToTenantAsync(
            TestConstants.TestTenantId, Arg.Any<RealtimeEnvelope>(), Arg.Any<CancellationToken>());
    }
}
