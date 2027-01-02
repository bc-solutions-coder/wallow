using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute.Extensions;
using OpenIddict.Abstractions;
using Wallow.Branding.Domain.Entities;
using Wallow.Branding.Infrastructure.Persistence;
using Wallow.Branding.Infrastructure.Repositories;
using Wallow.Shared.Contracts.Branding.Events;
using Wallow.Shared.Infrastructure.Core.Auditing;
using Wallow.Shared.Infrastructure.Core.Messaging;
using Wallow.Shared.Kernel.MultiTenancy;
using Wallow.Tests.Common.Factories;
using Wallow.Tests.Common.Helpers;
using Wolverine;
using Wolverine.EntityFrameworkCore;
using Wolverine.Runtime;

namespace Wallow.Api.Tests.Integration.Branding;

[Collection(nameof(ApiIntegrationTestCollection))]
[Trait("Category", "Integration")]
public sealed class BrandingDeliveryTests(WallowApiFactory factory)
{
    [Fact]
    public async Task InterruptedFlush_PreservesBothReceiversAndDeliversFromTheCommittedRow()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        IWolverineRuntime runtime = factory.Services.GetRequiredService<IWolverineRuntime>();
        HashSet<Guid> prior = (await runtime.Storage.Admin.AllIncomingAsync()).Select(item => item.Id).ToHashSet();
        string clientId = $"branding-{Guid.NewGuid():N}";
        Guid actorId = Guid.NewGuid();

        using (IServiceScope scope = factory.Services.CreateScope())
        {
            IServiceProvider services = scope.ServiceProvider;
            using IDisposable binding = (await services.GetRequiredService<IWorkerTenantScope>()
                .BindAsync(TestConstants.TestTenantId, null, ct))();
            IOpenIddictApplicationManager applications = services.GetRequiredService<IOpenIddictApplicationManager>();
            await applications.CreateAsync(new OpenIddictApplicationDescriptor
            {
                ClientId = clientId,
                ClientType = OpenIddictConstants.ClientTypes.Public,
                DisplayName = "Initial"
            }, ct);

            BrandingDbContext db = services.GetRequiredService<BrandingDbContext>();
            // Enroll and persist using Wolverine. Interrupt only the in-memory dispatch after commit.
            IDbContextOutbox interrupted = Substitute.ForTypeForwardingTo<IDbContextOutbox, DbContextOutbox>(
                runtime, services.GetServices<IDomainEventScraper>());
            interrupted.Configure().FlushOutgoingMessagesAsync()
                .Returns(Task.FromException(new IOException("Dispatch interrupted")));
            ClientBrandingRepository repository = new(db, interrupted);
            repository.Add(ClientBranding.Create(clientId, "Committed", logoStorageKey: "client-logos/current.png"));
            ClientBrandingUpdatedEvent updated = new()
            {
                ClientId = clientId,
                DisplayName = "Committed",
                OrganizationId = db.CurrentTenantId.Value,
                ActorId = actorId
            };

            Func<Task> publish = () => repository.SaveChangesAndPublishAsync(updated, ct);
            await publish.Should().ThrowAsync<IOException>().WithMessage("Dispatch interrupted");
        }

        Envelope[] recovered = (await runtime.Storage.Admin.AllIncomingAsync())
            .Where(item => !prior.Contains(item.Id) && item.MessageType == typeof(ClientBrandingUpdatedEvent).FullName)
            .ToArray();
        recovered.Should().HaveCount(2);
        string tenant = TestConstants.TestTenantId.ToString("D");
        recovered.Should().OnlyContain(item => item.TenantId == tenant && item.Headers[TenantDelivery.TenantHeader] == tenant);
        recovered.Select(item => item.Destination).Should().OnlyHaveUniqueItems();
        await runtime.EnqueueDirectlyAsync(recovered);
        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        // The first replay can include code generation for both independent receivers.
        deadline.CancelAfter(TimeSpan.FromMinutes(2));
        foreach (Envelope envelope in recovered)
        {
            while (!await runtime.Storage.Inbox.IsHandledAsync(envelope, deadline.Token))
            {
                await Task.Delay(100, deadline.Token);
            }
        }

        using IServiceScope read = factory.Services.CreateScope();
        using IDisposable owner = (await read.ServiceProvider.GetRequiredService<IWorkerTenantScope>()
            .BindAsync(TestConstants.TestTenantId, null, ct))();
        BrandingDbContext committed = read.ServiceProvider.GetRequiredService<BrandingDbContext>();
        (await committed.ClientBrandings.SingleAsync(row => row.ClientId == clientId, ct))
            .LogoStorageKey.Should().Be("client-logos/current.png");
        AuthAuditDbContext audit = read.ServiceProvider.GetRequiredService<AuthAuditDbContext>();
        (await audit.AuthAuditEntries.SingleAsync(entry => entry.ClientId == clientId, ct))
            .ActorId.Should().Be(actorId);
        IOpenIddictApplicationManager manager = read.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
        object? application = await manager.FindByClientIdAsync(clientId, ct);
        (await manager.GetDisplayNameAsync(application!, ct)).Should().Be("Committed");
    }
}
