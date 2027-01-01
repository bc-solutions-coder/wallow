using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using MimeKit;
using Npgsql;
using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Notifications.Domain.Channels.Email.Entities;
using Wallow.Notifications.Domain.Channels.Email.Enums;
using Wallow.Notifications.Domain.Channels.Email.ValueObjects;
using Wallow.Notifications.Domain.Preferences;
using Wallow.Notifications.Domain.Preferences.Entities;
using Wallow.Notifications.Infrastructure.Delivery;
using Wallow.Notifications.Infrastructure.Extensions;
using Wallow.Notifications.Infrastructure.Jobs;
using Wallow.Notifications.Infrastructure.Persistence;
using Wallow.Shared.Contracts.Identity;
using Wallow.Shared.Kernel.Extensions;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Notifications.Tests.Infrastructure.Delivery;

// scripts/test-apprise.sh --managed supplies an isolated Compose network and a locked login.
[Trait("Category", "E2E")]
[Trait("Fixture", "ManagedEmail")]
public sealed partial class ManagedEmailJourneyTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static EmailRoute Route(TenantId tenant) => new()
    {
        TenantId = tenant.Value,
        Purpose = "inquiry-status",
        SenderProfile = "notices",
        Policy = EmailPolicy.Guest,
        Revision = "v1",
        Enabled = true,
        Origin = "http://apprise:8000",
        ConfigurationKey = "wallowtest",
        Tag = "email",
        Username = "wallow",
        Password = Environment.GetEnvironmentVariable("APPRISE_TEST_SENDER_PASSWORD")!
    };

    private static ServiceProvider Services(Clock clock, bool sharedEnabled = false, IIdentityMailReader? identity = null)
    {
        string password = Environment.GetEnvironmentVariable("APPRISE_TEST_DB_PASSWORD")!;
        ArgumentException.ThrowIfNullOrEmpty(password);
        ArgumentException.ThrowIfNullOrEmpty(Environment.GetEnvironmentVariable("APPRISE_TEST_SENDER_PASSWORD"));
        IConfiguration config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Notifications:ManagedEmail:SharedEnabled"] = sharedEnabled ? "true" : "false",
            ["AuthUrl"] = "https://auth.example.org",
            ["ServiceUrls:WebUrl"] = "https://web.example.org",
            ["ConnectionStrings:DefaultConnection"] =
                $"Host=apprise-postgres;Database=wallow;Username=postgres;Password={password}"
        }).Build();
        IHostEnvironment environment = Substitute.For<IHostEnvironment>();
        environment.EnvironmentName.Returns("Testing");
        ServiceCollection services = new();
        services.AddSingleton(environment);
        services.AddSingleton(config);
        if (identity is not null)
        {
            services.AddSingleton(identity);
        }
        services.AddLogging();
        services.AddSharedKernel();
        services.AddSingleton<TimeProvider>(clock);
        services.ConfigureHttpClientDefaults(builder => builder.AddStandardResilienceHandler());
        services.AddNotificationsModule(config);
        services.AddSingleton<AfterAcceptance>();
        services.AddHttpClient(nameof(AppriseClient)).AddHttpMessageHandler(sp =>
            new LostAcknowledgement(sp.GetRequiredService<AfterAcceptance>()));
        return services.BuildServiceProvider(validateScopes: true);
    }

    private static async Task<EmailSubmission> SubmitAsync(IServiceProvider services, ManagedEmail request, CancellationToken ct)
    {
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        using IDisposable binding = scope.ServiceProvider.GetRequiredService<ITenantContextFactory>().CreateScope(request.TenantId);
        return await scope.ServiceProvider.GetRequiredService<IEmailDeliveryService>().EnqueueAsync(request, ct);
    }

    public static bool IsFixture => Environment.GetEnvironmentVariable("WALLOW_MANAGED_EMAIL_FIXTURE") == "1";

    [Fact(Skip = "Requires scripts/test-apprise.sh --managed", SkipUnless = nameof(IsFixture))]
    public async Task CommittedDeliveries_ReachOnlyOriginalMailboxes_AndRecoverSafely()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Clock clock = new();
        await using ServiceProvider services = Services(clock);
        TenantId tenant = TenantId.New();
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        ITenantContextSetter setter = scope.ServiceProvider.GetRequiredService<ITenantContextSetter>();
        setter.SetTenant(tenant);
        NotificationsDbContext db = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
        setter.Clear();
        const string original = "20260329204555_InitialCreate";
        await db.Database.MigrateAsync(ct);
        await db.Database.MigrateAsync(original, ct);
        await db.Database.MigrateAsync(ct);
        ManagedEmailOptions settings = services.GetRequiredService<IOptionsMonitor<ManagedEmailOptions>>().CurrentValue;
        EmailDispatchWorker worker = services.GetServices<IHostedService>().OfType<EmailDispatchWorker>().Single();
        EmailRoute route = Route(tenant);
        settings.Routes.Add(route);
        string marker = Guid.NewGuid().ToString("N");
        ManagedEmail first = new(tenant, Guid.NewGuid(), clock.Now, route.Purpose, route.SenderProfile,
            EmailPolicy.Guest, null, [new("Guest+Case@example.org")], marker, $"<p>Reviewed {marker}</p>");
        ManagedEmail changed = first with { Destinations = [new("late@example.net")] };
        ManagedEmail empty = first with { SourceId = Guid.NewGuid(), Destinations = [] };
        ManagedEmail other = first with { SourceId = Guid.NewGuid(), Destinations = [new("Person@example.net")] };

        (await SubmitAsync(services, first, ct)).Status.Should().Be(SubmissionStatus.Disabled);
        settings.EnqueueEnabled = true;
        (await SubmitAsync(services, first with { TenantId = TenantId.Platform }, ct)).Status.Should().Be(SubmissionStatus.Blocked);
        (await SubmitAsync(services, first with { OccurredAt = clock.Now.AddDays(-31) }, ct)).Status.Should().Be(SubmissionStatus.OutsideReplayWindow);
        (await SubmitAsync(services, first with { Destinations = [new("a@example.org,b@example.org")] }, ct))
            .Status.Should().Be(SubmissionStatus.Invalid);
        EmailSubmission[] concurrent = await Task.WhenAll(SubmitAsync(services, first, ct), SubmitAsync(services, first, ct));
        concurrent.Select(r => r.Status).Should().BeEquivalentTo([SubmissionStatus.Recorded, SubmissionStatus.Duplicate]);
        concurrent[0].OperationId.Should().Be(concurrent[1].OperationId);
        (await SubmitAsync(services, changed, ct)).Status.Should().Be(SubmissionStatus.Duplicate);
        (await SubmitAsync(services, empty, ct)).Status.Should().Be(SubmissionStatus.Recorded);
        (await SubmitAsync(services, other, ct)).Status.Should().Be(SubmissionStatus.Recorded);
        TenantId secondTenant = TenantId.New();
        settings.Routes.Add(Route(secondTenant));
        ManagedEmail second = first with { TenantId = secondTenant, Destinations = [new("tenant2@example.org")] };
        (await SubmitAsync(services, second, ct)).Status.Should().Be(SubmissionStatus.Recorded);
        AmbientTenant.Current.Should().Be(default(TenantId));
        await worker.RunOnceAsync(ct);
        db.CurrentTenantId.Should().Be(tenant);
        EmailMessage[] queued = await db.EmailMessages.ToArrayAsync(ct);
        queued.Should().HaveCount(2);
        foreach (EmailMessage message in queued)
        {
            message.Status.Should().Be(EmailStatus.Pending);
            message.To.Should().BeNull();
            message.ProtectedRecipient.Should().NotBeNullOrEmpty().And.NotContain("@").And.NotContain(marker);
            message.Content.Subject.Should().NotContain(marker);
            message.Content.Body.Should().NotContain(marker);
        }

        NotificationHealthWorker health = services.GetServices<IHostedService>().OfType<NotificationHealthWorker>().Single();
        (await health.RefreshAsync(ct)).Where(s => s.Outcome == "pending" && s.Oldest != null).Sum(s => s.Total).Should().Be(3);
        await File.WriteAllTextAsync("/rehearsal/pending", "ready", ct);
        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(2));
        while (!File.Exists("/rehearsal/resume"))
        {
            await Task.Delay(TimeSpan.FromMilliseconds(250), timeout.Token);
        }

        // Switch new work to v2. Only an explicitly retained v1 may drain this backlog.
        EmailRoute next = Route(tenant);
        next.Revision = "v2";
        next.ConfigurationKey = "wallowv2";
        next.Username = "next";
        next.Password = Environment.GetEnvironmentVariable("APPRISE_ROTATION_PASSWORD")!;
        settings.Routes.Remove(route);
        settings.Routes.Add(next);
        settings.DispatchEnabled = true;
        NotificationBacklog guard = new(services.GetRequiredService<IDbContextFactory<NotificationsDbContext>>(),
            Options.Create(settings), Options.Create(new ManagedSmsOptions()), Options.Create(new ManagedPushOptions()));
        settings.DispatchEnabled = false;
        await guard.VerifyAsync(ct);
        settings.DispatchEnabled = true;
        Func<Task> resume = () => guard.VerifyAsync(ct);
        await resume.Should().ThrowAsync<InvalidOperationException>().WithMessage("Pending notifications require*");
        settings.RetiringRoutes.Add(route);
        await guard.VerifyAsync(ct);
        ManagedEmail rotated = first with { SourceId = Guid.NewGuid(), Destinations = [new("rotated@example.org")] };
        (await SubmitAsync(services, rotated, ct)).Status.Should().Be(SubmissionStatus.Recorded);
        await Task.WhenAll(worker.RunOnceAsync(ct), worker.RunOnceAsync(ct));
        (await db.EmailMessages.Select(m => m.Status).ToArrayAsync(ct)).Should()
            .BeEquivalentTo([EmailStatus.Accepted, EmailStatus.Accepted, EmailStatus.Accepted]);
        (await db.EmailMessages.CountAsync(m => m.RetryCount == 1, ct)).Should().Be(3);
        (await db.EmailMessages.AnyAsync(m => m.ProtectedRecipient != null, ct)).Should().BeFalse();
        (await health.RefreshAsync(ct)).Where(s => s.Outcome == "accepted").Sum(s => s.Total).Should().Be(4);
        settings.RetiringRoutes.Clear();
        settings.Routes.Remove(next);
        settings.Routes.Add(route);
        db.SetTenant(secondTenant);
        (await db.EmailMessages.SingleAsync(ct)).Status.Should().Be(EmailStatus.Accepted);
        db.SetTenant(tenant);
        db.EmailMessages.RemoveRange(await db.EmailMessages.AsTracking().ToArrayAsync(ct));
        await db.SaveChangesAsync(ct);
        (await SubmitAsync(services, changed, ct)).Destinations.Should().BeEmpty();
        (await SubmitAsync(services, changed with { SourceId = empty.SourceId }, ct)).Destinations.Should().BeEmpty();

        // Simulate termination immediately before and after committing the start of an attempt.
        ManagedEmail recovery = first with { SourceId = Guid.NewGuid(), Destinations = [new("one@example.org"), new("two@example.org")] };
        (await SubmitAsync(services, recovery, ct)).Destinations.Should().HaveCount(2);
        EmailMessage[] leased = await db.EmailMessages.AsTracking().ToArrayAsync(ct);
        leased[0].Claim(clock.Now.AddSeconds(1));
        leased[1].Claim(clock.Now.AddSeconds(1));
        leased[1].BeginAttempt(clock.Now.AddSeconds(1));
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
        clock.Now = clock.Now.AddMinutes(2);
        route.Enabled = false;
        using EmailDispatchWorker restarted = ActivatorUtilities.CreateInstance<EmailDispatchWorker>(services);
        await restarted.RunOnceAsync(ct);
        (await db.EmailMessages.Select(m => m.Status).ToArrayAsync(ct)).Should()
            .BeEquivalentTo([EmailStatus.Suppressed, EmailStatus.Unknown]);

        // Simulate discovering a lost acknowledgement after payload expiry.
        await db.EmailMessages.Where(m => m.Status == EmailStatus.Unknown).ExecuteUpdateAsync(
            setters => setters.SetProperty(m => m.CreatedAt, DateTime.UtcNow.AddDays(-2)), ct);
        (await health.RefreshAsync(ct)).Single(s => s.Outcome == "unknown").Total.Should().Be(1);

        route.Enabled = true;
        UserId user = UserId.New();
        EmailRoute member = Route(tenant);
        member.Policy = EmailPolicy.Preference;
        member.NotificationType = "InquiryStatus";
        settings.Routes.Add(member);
        ManagedEmail optOut = first with
        {
            SourceId = Guid.NewGuid(),
            Policy = member.Policy,
            NotificationType = member.NotificationType,
            Destinations = [new("member@example.net", user)]
        };
        (await SubmitAsync(services, optOut, ct)).Destinations.Should().ContainSingle().Which.Should().Be(EmailStatus.Pending);
        db.ChannelPreferences.Add(ChannelPreference.Create(user.Value, ChannelType.Email, "*", clock, false));
        await db.SaveChangesAsync(ct);
        (await SubmitAsync(services, first with { SourceId = Guid.NewGuid() }, ct)).Status.Should().Be(SubmissionStatus.Recorded);
        route.Revision = "v2";
        await restarted.RunOnceAsync(ct);
        (await db.EmailMessages.CountAsync(m => m.FailureReason == "opted-out", ct)).Should().Be(1);
        (await db.EmailMessages.CountAsync(m => m.Status == EmailStatus.Blocked, ct)).Should().Be(1);
        await VerifyLegacyIsolationAsync(scope.ServiceProvider, first, clock, ct);
        Func<Task> downgrade = () => db.Database.MigrateAsync(original, ct);
        await downgrade.Should().ThrowAsync<PostgresException>().WithMessage("*Managed email receipts exist*");
        // EF commits each successful downgrade separately, including the empty platform table.
        await db.Database.MigrateAsync(ct);
        (await db.EmailOperations.AnyAsync(o => o.SourceId == empty.SourceId, ct)).Should().BeTrue();
        await VerifyMailAsync(first, ct);
        route.Revision = "v1";
        await VerifyUncertainSendsAsync(services, db, first, clock, ct);
        await VerifySharedEmailAsync(ct);
        await VerifyIdentityMailAsync(ct);
        await downgrade.Should().ThrowAsync<PostgresException>().WithMessage("*Keep platform delivery receipts*");
        (await db.PlatformEmails.AnyAsync(ct)).Should().BeTrue();
    }

    private static async Task VerifyLegacyIsolationAsync(IServiceProvider provider, ManagedEmail request, Clock clock,
        CancellationToken ct)
    {
        NotificationsDbContext db = provider.GetRequiredService<NotificationsDbContext>();
        EmailOperation operation = new(request.TenantId, Guid.NewGuid(), request.Purpose, clock.Now);
        db.EmailOperations.Add(operation);
        EmailMessage failed = EmailMessage.Queue(operation, "key", "protected", "revision",
            EmailContent.Create("Test", "Body"), null, clock.Now, null);
        failed.Claim(clock.Now);
        failed.BeginAttempt(clock.Now);
        failed.Complete(EmailStatus.Failed, clock.Now, "payload-rejected");
        db.EmailMessages.Add(failed);
        EmailMessage legacy = EmailMessage.Create(request.TenantId, EmailAddress.Create("legacy@example.org"), null,
            EmailContent.Create("Legacy", "Body"), clock);
        legacy.MarkAsFailed("failure", clock);
        db.EmailMessages.Add(legacy);
        await db.SaveChangesAsync(ct);
        await provider.GetRequiredService<RetryFailedEmailsJob>().ExecuteAsync(ct);
        await db.Entry(legacy).ReloadAsync(ct);
        await db.Entry(failed).ReloadAsync(ct);
        legacy.Status.Should().Be(EmailStatus.Failed);
        failed.Status.Should().Be(EmailStatus.Failed);
    }

    private static async Task VerifyMailAsync(ManagedEmail first, CancellationToken ct)
    {
        using SocketsHttpHandler handler = new() { UseProxy = false };
        using HttpClient http = new(handler, disposeHandler: false) { BaseAddress = new Uri("http://apprise-mailpit:8025/api/v1/") };
        using JsonDocument data = JsonDocument.Parse(await http.GetStringAsync("messages", ct));
        // Two fixture messages were delivered by the transport smoke test before the C# test.
        data.RootElement.GetProperty("total").GetInt32().Should().Be(6);
        List<string> recipients = [];
        foreach (JsonElement summary in data.RootElement.GetProperty("messages").EnumerateArray())
        {
            if (summary.GetProperty("Subject").GetString() != first.Subject)
            {
                continue;
            }
            string? id = summary.GetProperty("ID").GetString();
            await using Stream raw = await http.GetStreamAsync($"message/{id}/raw", ct);
            using MimeMessage mail = await MimeMessage.LoadAsync(raw, ct);
            string recipient = mail.To.Mailboxes.Single().Address;
            mail.Headers["Received"].Should().Contain($"for <{recipient}>;");
            string expected = recipient == "rotated@example.org" ? "next@example.org" : "notifications@example.org";
            mail.From.Mailboxes.Single().Address.Should().Be(expected);
            mail.Headers["Return-Path"].Should().Be($"<{expected}>");
            mail.HtmlBody!.Trim().Should().Be(first.Html);
            recipients.Add(recipient);
        }
        recipients.Should().BeEquivalentTo(["Guest+Case@example.org", "Person@example.net", "tenant2@example.org", "rotated@example.org"]);
    }
}
