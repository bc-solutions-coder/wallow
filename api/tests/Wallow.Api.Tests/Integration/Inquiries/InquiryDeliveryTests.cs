using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute.Extensions;
using Wallow.Inquiries.Application.Commands.SubmitInquiry;
using Wallow.Inquiries.Infrastructure.Persistence;
using Wallow.Shared.Contracts.Inquiries.Events;
using Wallow.Tests.Common.Factories;
using Wolverine;
using Wolverine.EntityFrameworkCore;
using Wolverine.ErrorHandling;
using Wolverine.Runtime;

namespace Wallow.Api.Tests.Integration.Inquiries;

[Collection(nameof(ApiIntegrationTestCollection))]
[Trait("Category", "Integration")]
public sealed class InquiryDeliveryTests(WallowApiFactory factory)
{
    [Fact]
    public async Task LosingTheProducerAfterCommitLeavesThreeRecoverableEnvelopes()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        IWolverineRuntime runtime = factory.Services.GetRequiredService<IWolverineRuntime>();
        HashSet<Guid> prior = (await runtime.Storage.Admin.AllIncomingAsync()).Select(item => item.Id).ToHashSet();
        string email = $"recovery-{Guid.NewGuid():N}@example.com";
        string tenant;

        // Use the real PostgreSQL outbox and suppress only its in-memory dispatch.
        using (IServiceScope producer = factory.Services.CreateScope())
        {
            InquiriesDbContext db = producer.ServiceProvider.GetRequiredService<InquiriesDbContext>();
            tenant = db.CurrentTenantId.Value.ToString();
            IDbContextOutbox interrupted = Substitute.ForTypeForwardingTo<IDbContextOutbox, DbContextOutbox>(
                runtime, producer.ServiceProvider.GetServices<IDomainEventScraper>());
            interrupted.Configure().FlushOutgoingMessagesAsync()
                .Returns(Task.FromException(new IOException("Dispatch interrupted")));

            Func<Task> submit = async () => await SubmitInquiryHandler.HandleAsync(
                new("Recovery", email, "555-0100", null, null, "Web", "Flexible", "June", "Test"),
                db, interrupted, new ConfigurationBuilder().Build(), TimeProvider.System, ct);
            IOException failure = (await submit.Should().ThrowAsync<IOException>().WithMessage("Dispatch interrupted")).Which;
            failure.Should().BeAssignableTo<ITerminalFailure>("Wolverine must recover the envelopes without rerunning the command");
        }

        using IServiceScope reader = factory.Services.CreateScope();
        InquiriesDbContext committed = reader.ServiceProvider.GetRequiredService<InquiriesDbContext>();
        (await committed.Inquiries.CountAsync(row => row.Email == email, ct)).Should().Be(1);
        Envelope[] recovered = (await runtime.Storage.Admin.AllIncomingAsync())
            .Where(item => !prior.Contains(item.Id) && item.MessageType == typeof(InquirySubmittedEvent).FullName)
            .ToArray();
        recovered.Should().HaveCount(3);
        recovered.Select(item => item.Destination).Should().OnlyHaveUniqueItems();
        recovered.Should().OnlyContain(item => item.Headers["X-Tenant-Id"] == tenant);

        // Recovered envelopes keep their original correlation IDs. Verify the durable
        // acknowledgements instead of asking a new tracking session to claim them.
        await runtime.EnqueueDirectlyAsync(recovered);
        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        foreach (Envelope envelope in recovered)
        {
            while (!await runtime.Storage.Inbox.IsHandledAsync(envelope, deadline.Token))
            {
                await Task.Delay(100, deadline.Token);
            }
        }
    }
}
