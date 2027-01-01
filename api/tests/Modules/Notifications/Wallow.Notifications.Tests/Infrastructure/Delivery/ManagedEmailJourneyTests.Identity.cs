using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using MimeKit;
using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Notifications.Domain.Channels.Email.Entities;
using Wallow.Notifications.Domain.Channels.Email.Enums;
using Wallow.Notifications.Infrastructure.Delivery;
using Wallow.Notifications.Infrastructure.Persistence;
using Wallow.Notifications.Tests.EventHandlers;
using Wallow.Shared.Contracts.Identity;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Notifications.Tests.Infrastructure.Delivery;

public sealed partial class ManagedEmailJourneyTests
{
    private sealed class Receipts(Dictionary<Guid, IdentityMailReceipt> operations) : IIdentityMailReader
    {
        public Task<IdentityMailReceipt?> FindAsync(Guid operationId, CancellationToken cancellationToken) =>
            Task.FromResult(operations.GetValueOrDefault(operationId));
    }

    private static async Task VerifyIdentityMailAsync(CancellationToken ct)
    {
        Clock clock = new();
        TenantId tenant = TenantId.New();
        IdentityMailCase[] cases = IdentityMailCase.All(tenant.Value, clock.Now).ToArray();
        Dictionary<Guid, IdentityMailReceipt> receipts = cases.ToDictionary(x => x.Receipt.OperationId, x => x.Receipt);
        IIdentityMailReader reader = new Receipts(receipts);
        using SocketsHttpHandler handler = new() { UseProxy = false };
        using HttpClient http = new(handler, disposeHandler: false) { BaseAddress = new Uri("http://apprise-mailpit:8025/api/v1/") };
        int before = await InboxSizeAsync();

        ServiceProvider Start()
        {
            ServiceProvider app = Services(clock, identity: reader);
            ManagedEmailOptions settings = app.GetRequiredService<IOptionsMonitor<ManagedEmailOptions>>().CurrentValue;
            settings.EnqueueEnabled = true;
            settings.DispatchEnabled = true;
            settings.IdentityEnabled = true;
            foreach (IdentityMailCase example in cases)
            {
                IdentityMailReceipt receipt = example.Receipt;
                EmailRoute route = Route(receipt.TenantId is null ? default : tenant);
                route.Purpose = receipt.Purpose;
                route.SenderProfile = IdentityMail.Sender;
                route.Policy = IdentityMail.Policy(receipt);
                route.NotificationType = route.Policy == EmailPolicy.Preference ? receipt.Purpose : null;
                (receipt.TenantId is null ? settings.PlatformRoutes : settings.Routes).Add(route);
            }
            return app;
        }

        async Task<int> InboxSizeAsync()
        {
            using JsonDocument data = JsonDocument.Parse(await http.GetStringAsync("messages", ct));
            return data.RootElement.GetProperty("total").GetInt32();
        }

        await using (ServiceProvider first = Start())
        {
            await using AsyncServiceScope initial = first.CreateAsyncScope();
            IIdentityMailDelivery receiver = initial.ServiceProvider.GetRequiredService<IIdentityMailDelivery>();
            foreach (IdentityMailCase example in cases)
            {
                await example.Receive(receiver, ct);
                AmbientTenant.Current.Should().Be(default(TenantId));
            }

            NotificationsDbContext db = initial.ServiceProvider.GetRequiredService<NotificationsDbContext>();
            PlatformEmail[] pending = await db.PlatformEmails.ToArrayAsync(ct);
            pending.Should().HaveCount(6);
            pending.Should().OnlyContain(m => m.Status == EmailStatus.Pending);
            pending.Should().OnlyContain(m => !m.ProtectedDestination.Contains('@') && !m.ProtectedDestination.Contains("001234"));
            (await db.EmailMessages.IgnoreQueryFilters().CountAsync(m => m.TenantId == tenant, ct)).Should().Be(13);
            (await InboxSizeAsync()).Should().Be(before);
        }

        // A fresh provider has no ambient tenant or tracked messages.
        await using ServiceProvider restarted = Start();
        await using AsyncServiceScope scope = restarted.CreateAsyncScope();
        IServiceProvider sp = scope.ServiceProvider;
        NotificationsDbContext store = sp.GetRequiredService<NotificationsDbContext>();
        await sp.GetRequiredService<PlatformEmailDelivery>().DispatchAsync(ct);
        await sp.GetRequiredService<PlatformEmailDelivery>().DispatchAsync(ct);
        (await store.PlatformEmails.CountAsync(m => m.Status == EmailStatus.Accepted, ct)).Should().Be(6);
        (await store.EmailMessages.IgnoreQueryFilters().CountAsync(m => m.TenantId == tenant && m.Status == EmailStatus.Pending, ct)).Should().Be(13);

        EmailDispatchWorker worker = restarted.GetServices<IHostedService>().OfType<EmailDispatchWorker>().Single();
        await worker.RunOnceAsync(ct);
        await worker.RunOnceAsync(ct);
        await worker.RunOnceAsync(ct);
        IIdentityMailDelivery replay = sp.GetRequiredService<IIdentityMailDelivery>();
        foreach (IdentityMailCase example in cases)
        {
            await example.Receive(replay, ct);
        }
        await worker.RunOnceAsync(ct);
        (await store.EmailMessages.IgnoreQueryFilters().CountAsync(m => m.TenantId == tenant && m.Status == EmailStatus.Accepted, ct)).Should().Be(13);
        (await InboxSizeAsync()).Should().Be(before + 19);
        using JsonDocument messages = JsonDocument.Parse(await http.GetStringAsync("messages?limit=50", ct));
        foreach (IdentityMailCase example in cases)
        {
            List<string> recipients = [];
            foreach (JsonElement summary in messages.RootElement.GetProperty("messages").EnumerateArray()
                .Where(m => m.GetProperty("Subject").GetString() == example.Subject))
            {
                string id = summary.GetProperty("ID").GetString()!;
                using Stream raw = await http.GetStreamAsync($"message/{id}/raw", ct);
                using MimeMessage email = await MimeMessage.LoadAsync(raw, ct);
                email.From.Mailboxes.Single().Address.Should().Be("notifications@example.org");
                email.HtmlBody.Should().Contain(example.Text);
                recipients.Add(email.To.Mailboxes.Single().Address);
            }
            recipients.Should().BeEquivalentTo(example.Receipt.Recipients.Distinct(StringComparer.Ordinal));
        }
    }
}
