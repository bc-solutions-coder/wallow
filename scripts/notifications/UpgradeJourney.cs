// Compiled as a test-only partial against each selected checkout by test-notification-upgrade.sh.
using System.Net;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using MimeKit;
using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Notifications.Domain.Channels.Email.Enums;
using Wallow.Notifications.Infrastructure.Delivery;
using Wallow.Notifications.Infrastructure.Persistence;
using Wallow.Shared.Kernel.Identity;

namespace Wallow.Notifications.Tests.Infrastructure.Delivery;

public sealed partial class ManagedEmailJourneyTests
{
    [Fact]
    [Trait("Fixture", "Upgrade")]
    public async Task ExchangeDurableWorkAcrossBuilds()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string stage = Environment.GetEnvironmentVariable("WALLOW_STEP")!;
        string revision = Environment.GetEnvironmentVariable("WALLOW_BUILD")!;
        typeof(EmailDispatchWorker).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!
            .InformationalVersion.Should().EndWith(revision);

        TenantId tenant = TenantId.Create(Guid.Parse("66cef702-1259-44d7-b536-122176f48eaf"));
        Clock clock = new();
        await using ServiceProvider services = Services(clock);
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        NotificationsDbContext db = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
        db.SetTenant(tenant);
        if (stage is "seed" or "migrate" or "migrate-restore")
        {
            await db.Database.MigrateAsync(ct);
        }
        (await db.Database.GetPendingMigrationsAsync(ct)).Should().BeEmpty();
        if (stage is "migrate" or "migrate-restore")
        {
            await File.WriteAllTextAsync("/proof/" + stage, revision, ct);
            return;
        }

        EmailRoute first = Route(tenant);
        EmailRoute next = Route(tenant);
        next.Revision = "v2";
        next.ConfigurationKey = "wallowv2";
        next.Username = "next";
        next.Password = Environment.GetEnvironmentVariable("APPRISE_ROTATION_PASSWORD")!;
        ManagedEmailOptions settings = services.GetRequiredService<IOptionsMonitor<ManagedEmailOptions>>().CurrentValue;
        settings.Routes.Add(stage == "seed" ? first : next);
        settings.EnqueueEnabled = true;
        NotificationBacklog guard = new(services.GetRequiredService<IDbContextFactory<NotificationsDbContext>>(),
            Options.Create(settings), Options.Create(new ManagedSmsOptions()), Options.Create(new ManagedPushOptions()));
        EmailDispatchWorker worker = services.GetServices<IHostedService>().OfType<EmailDispatchWorker>().Single();

        ManagedEmail message = new(tenant, Guid.Parse("b2500403-1baf-44ab-9869-2a2991eb3091"), clock.Now,
            first.Purpose, first.SenderProfile, EmailPolicy.Guest, null, [new("original@example.org")],
            "Upgrade fixture", "<p>Original protected payload</p>");
        ManagedEmail NewRequest(string recipient) => message with
        {
            SourceId = Guid.NewGuid(),
            Destinations = [new(recipient + "@example.org")],
            Html = $"<p>{recipient} protected payload</p>"
        };

        if (stage == "seed")
        {
            (await SubmitAsync(services, message, ct)).Status.Should().Be(SubmissionStatus.Recorded);
            await worker.RunOnceAsync(ct);
            (await db.EmailMessages.SingleAsync(ct)).RouteRevision.Should().Be(first.Fingerprint());
            await CheckReceiptsAsync([], ct);
            await File.WriteAllTextAsync("/proof/" + stage, revision, ct);
            return;
        }

        bool paused = stage is "check" or "paused";
        await guard.VerifyFenceAsync("managed", paused, ct);
        Func<Task> wrongFence = () => guard.VerifyFenceAsync("managed", !paused, ct);
        await wrongFence.Should().ThrowAsync<InvalidOperationException>();
        if (stage == "check")
        {
            settings.DispatchEnabled = true;
            Func<Task> unsafeResume = () => guard.VerifyAsync(ct);
            await unsafeResume.Should().ThrowAsync<InvalidOperationException>().WithMessage("Pending notifications require*");
            settings.RetiringRoutes.Add(first);
            await guard.VerifyAsync(ct);
            settings.DispatchEnabled = false;
            (await SubmitAsync(services, NewRequest("rotated"), ct)).Status.Should().Be(SubmissionStatus.Recorded);
            await worker.RunOnceAsync(ct);
            (await db.EmailMessages.Select(m => m.RouteRevision).ToListAsync(ct))
                .Should().BeEquivalentTo([first.Fingerprint(), next.Fingerprint()]);
            await CheckReceiptsAsync([], ct);
            await File.WriteAllTextAsync("/proof/" + stage, revision, ct);
            return;
        }

        if (stage == "forward")
        {
            settings.RetiringRoutes.Add(first);
            settings.DispatchEnabled = true;
            await guard.VerifyAsync(ct);
            await worker.RunOnceAsync(ct);
            await CheckReceiptsAsync(["original", "rotated"], ct);
            settings.RetiringRoutes.Clear();
            // Simulate an ambiguous acknowledgement only after Mailpit received the mail.
            (await SubmitAsync(services, NewRequest("uncertain"), ct)).Status.Should().Be(SubmissionStatus.Recorded);
            AfterAcceptance failure = services.GetRequiredService<AfterAcceptance>();
            failure.Once = response => response.StatusCode = HttpStatusCode.FailedDependency;
            await worker.RunOnceAsync(ct);
            failure.Once.Should().BeNull();
            settings.DispatchEnabled = false;
            (await SubmitAsync(services, NewRequest("backlog"), ct)).Status.Should().Be(SubmissionStatus.Recorded);
        }
        else
        {
            stage.Should().BeOneOf("paused", "rollback", "restored");
            settings.DispatchEnabled = !paused;
            await guard.VerifyAsync(ct);
            (await SubmitAsync(services, message, ct)).Status.Should().Be(SubmissionStatus.Duplicate);
            await worker.RunOnceAsync(ct);
        }
        bool drained = stage is "rollback" or "restored";
        (await db.EmailMessages.CountAsync(m => m.Status == EmailStatus.Unknown, ct)).Should().Be(1);
        (await db.EmailMessages.CountAsync(m => m.DueAt != null, ct)).Should().Be(drained ? 0 : 1);
        (await db.EmailMessages.CountAsync(m => m.ProtectedRecipient != null, ct)).Should().Be(drained ? 0 : 1);
        (await db.EmailMessages.CountAsync(m => m.Status == EmailStatus.Accepted, ct))
            .Should().Be(stage == "restored" ? 0 : drained ? 3 : 2);
        await CheckReceiptsAsync(drained ? ["original", "rotated", "uncertain", "backlog"] :
            ["original", "rotated", "uncertain"], ct);
        await File.WriteAllTextAsync("/proof/" + stage, revision, ct);
    }

    private static async Task CheckReceiptsAsync(string[] expected, CancellationToken ct)
    {
        using HttpClient sink = new() { BaseAddress = new Uri("http://apprise-mailpit:8025/api/v1/") };
        HashSet<string> receipts = await ReadIdsAsync(sink, ct);
        receipts.Should().HaveCount(expected.Length);
        List<string> recipients = [];
        foreach (string id in receipts)
        {
            await using Stream raw = await sink.GetStreamAsync($"message/{id}/raw", ct);
            using MimeMessage mail = await MimeMessage.LoadAsync(raw, ct);
            mail.Subject.Should().Be("Upgrade fixture");
            mail.Cc.Count.Should().Be(0);
            mail.Bcc.Count.Should().Be(0);
            string address = mail.To.Mailboxes.Single().Address;
            recipients.Add(address);
            string sender = address == "original@example.org" ? "notifications@example.org" : "next@example.org";
            mail.From.Mailboxes.Single().Address.Should().Be(sender);
            mail.Headers["Return-Path"].Should().Be($"<{sender}>");
            mail.Headers["Received"].Should().Contain($"for <{address}>;");
            string label = address == "original@example.org" ? "Original" : address.Split('@')[0];
            mail.HtmlBody!.Trim().Should().Be($"<p>{label} protected payload</p>");
        }
        recipients.Should().BeEquivalentTo(expected.Select(local => local + "@example.org"));
    }
}
