using System.Reflection;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Abstractions;
using Wallow.Branding.Domain.Entities;
using Wallow.Branding.Infrastructure.Persistence;
using Wallow.Modules.Registry;
using Wallow.Shared.Contracts.Branding.Events;
using Wallow.Shared.Infrastructure.AsyncApi;
using Wallow.Shared.Infrastructure.Core.Auditing;
using Wallow.Shared.Infrastructure.Modules;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;
using Wallow.Shared.Kernel.Settings;
using Wallow.Tests.Common.Factories;
using Wallow.Tests.Common.Helpers;
using Wolverine;
using Wolverine.Runtime;
using Wolverine.Runtime.Serialization;
using Wolverine.Tracking;

namespace Wallow.Api.Tests.Integration;

[Collection(nameof(ApiIntegrationTestCollection))]
[Trait("Category", "Integration")]
public sealed class EventCatalogIntegrationTests(WallowApiFactory factory)
{
    [Fact]
    public async Task SharedSettingsHandlers_InvalidateOnlyTheirOwnCacheEntries()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
        IServiceProvider services = scope.ServiceProvider;
        IDistributedCache cache = services.GetRequiredService<IDistributedCache>();
        IMessageBus bus = services.GetRequiredService<IMessageBus>();
        TenantId tenant = TenantId.Create(TestConstants.TestTenantId);
        UserId user = UserId.New();
        string tenantKey = $"settings:identity:{tenant.Value}";
        string userKey = $"{tenantKey}:{user.Value}";
        string otherKey = $"settings:identity:{TenantId.New().Value}:{user.Value}";
        foreach (string key in new[] { tenantKey, userKey, otherKey })
        {
            await cache.SetStringAsync(key, "cached", new DistributedCacheEntryOptions
            {
                AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(2),
            }, ct);
        }

        await bus.InvokeAsync(new TenantSettingChangedEvent(tenant, "key", "identity"), ct);
        (await cache.GetStringAsync(tenantKey, ct)).Should().BeNull();
        (await cache.GetStringAsync(userKey, ct)).Should().Be("cached");

        await bus.InvokeAsync(new UserSettingChangedEvent(user, tenant, "key", "identity"), ct);
        (await cache.GetStringAsync(userKey, ct)).Should().BeNull();
        (await cache.GetStringAsync(otherKey, ct)).Should().Be("cached");
        await cache.RemoveAsync(otherKey, ct);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DeclaredConsumersMatchTheEnabledWolverineGraph(bool notifications)
    {
        using WebApplicationFactory<Program>? disabled = notifications ? null : factory.WithWebHostBuilder(builder =>
            builder.UseSetting("FeatureManagement:Modules.Notifications", "false"));
        IServiceProvider services = disabled?.Services ?? factory.Services;
        WolverineRuntime runtime = (WolverineRuntime)services.GetRequiredService<IWolverineRuntime>();
        Assembly[] handlers =
        [
            typeof(Program).Assembly, typeof(IWallowModule).Assembly,
            .. WallowModuleRegistry.All.Where(module => notifications || module.Name != "Notifications")
                .SelectMany(module => module.HandlerAssemblies)
        ];
        IReadOnlyList<EventFlowInfo> flows = new EventFlowDiscovery().Discover(PublicEventContracts.Assemblies, handlers);
        flows.Should().HaveCount(47);

        foreach (EventFlowInfo flow in flows)
        {
            string[] routes = runtime.Handlers.AllChains()
                .Where(chain => chain.MessageType == flow.EventType)
                .SelectMany(chain => chain.HandlerCalls())
                .Select(call => $"{call.HandlerType.Namespace!.Split('.')[1]}.{call.HandlerType.Name}.{call.Method.Name}").ToArray();
            string[] documented = flow.Consumers
                .Select(handler => $"{handler.Module}.{handler.HandlerTypeName}.{handler.HandlerMethodName}").ToArray();
            routes.Should().BeEquivalentTo(documented, $"the catalog must match registered consumers for {flow.EventTypeName}");
            flow.Consumers.Should().OnlyHaveUniqueItems();
        }

        EventFlowInfo branding = flows.Single(flow => flow.EventType == typeof(ClientBrandingUpdatedEvent));
        branding.SourceModule.Should().Be("Branding");
        branding.Consumers.Should().BeEquivalentTo(new ConsumerInfo[]
        {
            new("Identity", "AuthAuditEventHandlers", "Handle", false),
            new("Identity", "ClientBrandingUpdatedHandler", "HandleAsync", false)
        });
        flows.SelectMany(flow => flow.Consumers).Any(handler => handler.Module == "Notifications").Should().Be(notifications);
        flows.Where(flow => flow.EventTypeName is "UserEmailChangedEvent" or "UserEmailChangeRequestedEvent")
            .Should().HaveCount(2).And.OnlyContain(flow => flow.Consumers.Count == 0);

        string[] operations = new AsyncApiDocumentGenerator(flows.ToArray()).GenerateDocument()["operations"]!
            .AsObject().Where(operation => operation.Key.StartsWith("Identity.subscribe.ClientBrandingUpdatedEvent", StringComparison.Ordinal))
            .Select(operation => operation.Value!["summary"]!.GetValue<string>()).ToArray();
        operations.Should().HaveCount(2).And.Contain(text => text.EndsWith("ClientBrandingUpdatedHandler.HandleAsync", StringComparison.Ordinal))
            .And.Contain(text => text.EndsWith("AuthAuditEventHandlers.Handle", StringComparison.Ordinal));
    }

    [Fact]
    public async Task StoredVersionOneBrandingEnvelopeAuditsAndReadsTheLatestDisplayName()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        // Fixed wire values, independent of the current CLR type, serializer and record constructors.
        const string stored = """
            {
              "messageType":"Wallow.Shared.Contracts.Branding.Events.ClientBrandingUpdatedEvent",
              "contentType":"application/json",
              "headers":{"X-Tenant-Id":"00000000-0000-0000-0000-000000000100"},
              "data":{
                "eventId":"02f67c3b-5e4c-4d53-9876-1bb9674c1806",
                "occurredAt":"2026-02-03T09:00:00Z",
                "clientId":"catalog-replay-v1",
                "organizationId":"00000000-0000-0000-0000-000000000100",
                "actorId":"2e5faf7e-4e98-43cd-917c-b67dad8cb192",
                "displayName":"Outdated event name",
                "ipAddress":"192.0.2.10"
              }
            }
            """;
        using JsonDocument document = JsonDocument.Parse(stored);
        JsonElement row = document.RootElement;
        Envelope envelope = new()
        {
            MessageType = row.GetProperty("messageType").GetString()!,
            ContentType = row.GetProperty("contentType").GetString()!,
            Data = Encoding.UTF8.GetBytes(row.GetProperty("data").GetRawText())
        };
        string tenant = row.GetProperty("headers").GetProperty("X-Tenant-Id").GetString()!;
        envelope.Headers["X-Tenant-Id"] = tenant;
        WolverineRuntime runtime = (WolverineRuntime)factory.Services.GetRequiredService<IWolverineRuntime>();
        runtime.Handlers.TryFindMessageType(envelope.MessageType, out Type? type).Should().BeTrue();
        IMessageSerializer serializer = runtime.Options.DetermineSerializer(envelope);
        ClientBrandingUpdatedEvent message = (ClientBrandingUpdatedEvent)serializer.ReadFromData(type!, envelope)!;
        message.EventId.Should().Be(Guid.Parse("02f67c3b-5e4c-4d53-9876-1bb9674c1806"));
        message.DisplayName.Should().Be("Outdated event name");
        message.OrganizationId.Should().Be(Guid.Parse(tenant));

        using (IServiceScope seed = factory.Services.CreateScope())
        {
            using IDisposable binding = (await seed.ServiceProvider.GetRequiredService<IWorkerTenantScope>()
                .BindAsync(TestConstants.TestTenantId, null, ct))();
            IOpenIddictApplicationManager manager = seed.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
            await manager.CreateAsync(new OpenIddictApplicationDescriptor
            {
                ClientId = message.ClientId,
                ClientType = OpenIddictConstants.ClientTypes.Public,
                DisplayName = "Initial name"
            }, ct);
            BrandingDbContext branding = seed.ServiceProvider.GetRequiredService<BrandingDbContext>();
            branding.ClientBrandings.Add(ClientBranding.Create(message.ClientId, "Current branding"));
            await branding.SaveChangesAsync(ct);
        }

        ITrackedSession replay = await factory.Services.TrackActivity().Timeout(TimeSpan.FromSeconds(60))
            .ExecuteAndWaitAsync(async Task (IMessageContext bus) =>
                await bus.PublishAsync(message, new DeliveryOptions().WithHeader("X-Tenant-Id", tenant)));
        replay.MessageSucceeded.RecordsInOrder()
            .Where(record => record.Message is ClientBrandingUpdatedEvent updated && updated.EventId == message.EventId)
            .Select(record => record.Envelope!.Destination).Should().HaveCount(2).And.OnlyHaveUniqueItems();

        using IServiceScope read = factory.Services.CreateScope();
        using IDisposable owner = (await read.ServiceProvider.GetRequiredService<IWorkerTenantScope>()
            .BindAsync(TestConstants.TestTenantId, null, ct))();
        AuthAuditDbContext audit = read.ServiceProvider.GetRequiredService<AuthAuditDbContext>();
        AuthAuditEntry entry = await audit.AuthAuditEntries.SingleAsync(item => item.ClientId == message.ClientId, ct);
        entry.EventType.Should().Be("ClientBrandingUpdated");
        entry.ActorId.Should().Be(Guid.Parse("2e5faf7e-4e98-43cd-917c-b67dad8cb192"));
        entry.TenantId.Should().Be(message.OrganizationId);
        entry.OccurredAt.Should().Be(message.OccurredAt);
        IOpenIddictApplicationManager applications = read.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
        object? application = await applications.FindByClientIdAsync(message.ClientId, ct);
        (await applications.GetDisplayNameAsync(application!, ct)).Should().Be("Current branding");
    }
}
