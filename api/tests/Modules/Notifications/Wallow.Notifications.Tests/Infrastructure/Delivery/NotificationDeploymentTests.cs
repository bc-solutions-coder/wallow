using System.Diagnostics.Metrics;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Notifications.Application.Channels.Email.Interfaces;
using Wallow.Notifications.Application.Channels.Sms.Interfaces;
using Wallow.Notifications.Domain.Delivery;
using Wallow.Notifications.Infrastructure.Delivery;
using Wallow.Notifications.Infrastructure.Extensions;
using Wallow.Notifications.Infrastructure.Persistence;
using Wallow.Shared.Kernel.Identity;

namespace Wallow.Notifications.Tests.Infrastructure.Delivery;

[CollectionDefinition("Notification deployment", DisableParallelization = true)]
public sealed class NotificationDeploymentCollection;

[Collection("Notification deployment")]
public sealed class NotificationDeploymentTests
{
    private static IHostEnvironment Production()
    {
        IHostEnvironment host = Substitute.For<IHostEnvironment>();
        host.EnvironmentName.Returns(Environments.Production);
        return host;
    }

    private static ConfigurationManager Settings(string mode) => new()
    {
        ["Notifications:Mode"] = mode,
        ["Notifications:GatewayOrigin"] = "https://gateway.example.org:8443",
        ["ConnectionStrings:DefaultConnection"] = "Host=database.invalid",
        ["Smtp:Host"] = "mail.invalid",
        ["Smtp:Username"] = "operator",
        ["Smtp:Password"] = "smtp-secret",
        ["Smtp:UseSsl"] = "true",
        ["Smtp:Port"] = "587",
        ["Smtp:DefaultFromAddress"] = "sender@example.org"
    };

    [Theory]
    [InlineData("disabled", false, false)]
    [InlineData("direct", true, false)]
    [InlineData("direct", false, true)]
    public async Task StopPreventsEvenLegacyProviders(string mode, bool paused, bool recovery)
    {
        using ConfigurationManager config = Settings(mode);
        config["Notifications:SendPaused"] = paused.ToString();
        config["Notifications:RecoveryRequired"] = recovery.ToString();
        NotificationDeployment.Configure(config, Production()).Should().BeTrue();
        ServiceCollection services = new();
        services.AddNotificationsModule(config);
        await using ServiceProvider provider = services.BuildServiceProvider();
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        CancellationToken ct = TestContext.Current.CancellationToken;
        IEmailProvider email = scope.ServiceProvider.GetRequiredService<IEmailProvider>();
        (await email.SendAsync(new("a@example.org", null, "sample", "message"), ct)).Success.Should().BeFalse();
        ISmsProvider sms = scope.ServiceProvider.GetRequiredService<ISmsProvider>();
        (await sms.SendAsync("+12025550100", "message", ct)).Success.Should().BeFalse();
        scope.ServiceProvider.GetRequiredService<IOptions<ManagedPushOptions>>().Value.DispatchEnabled.Should().BeFalse();
    }

    [Fact]
    public void FileIsValidatedOnceAndCannotBeOverridden()
    {
        using ConfigurationManager config = Settings("mixed");
        config["Notifications:SendPaused"] = "true";
        string path = Path.GetTempFileName();
        config["Notifications:ConfigFile"] = path;
        try
        {
            Guid id = Guid.NewGuid();
            string route = JsonSerializer.Serialize(new
            {
                TenantId = id,
                Purpose = "InquirySubmitted",
                SenderProfile = "inquiries",
                Policy = "Required",
                Origin = "https://gateway.example.org:8443",
                ConfigurationKey = "inquiries",
                Username = "wallow",
                Password = new string('x', 40),
                Enabled = true,
                Tag = "email",
                Revision = "v1"
            });
            string valid = """{"ManagedEmail":{"EnqueueEnabled":true,"DispatchEnabled":true,"Routes":[""" + route + "]}}";
            foreach (string invalid in new[]
            {
                valid.Replace("https:", "http:", StringComparison.Ordinal),
                valid.Replace("gateway.example.org", "other.example.org", StringComparison.Ordinal),
                valid.Replace("inquiries", "unknown", StringComparison.Ordinal),
                valid.Replace("email", "email,sms", StringComparison.Ordinal),
                valid.Replace(route, route + "," + route, StringComparison.Ordinal),
                valid.Replace("v1", "v1\",\"Revision\":\"v2", StringComparison.Ordinal),
                valid.Replace("DispatchEnabled", "Unexpected", StringComparison.Ordinal)
            })
            {
                File.WriteAllText(path, invalid);
                NotificationDeployment.Configure(config, Production()).Should().BeFalse();
            }
            File.WriteAllText(path, valid);
            using ConfigurationManager overrides = Settings("mixed");
            overrides["Notifications:ConfigFile"] = path;
            overrides["Notifications:ManagedSms:DispatchEnabled"] = "true";
            NotificationDeployment.Configure(overrides, Production()).Should().BeFalse();
            NotificationDeployment.Configure(config, Production()).Should().BeTrue();
            ServiceCollection services = new();
            services.AddNotificationsModule(config);
            config["Notifications:ManagedEmail:DispatchEnabled"] = "true";
            using ServiceProvider provider = services.BuildServiceProvider();
            ManagedEmailOptions options = provider.GetRequiredService<IOptionsMonitor<ManagedEmailOptions>>().CurrentValue;
            options.DispatchEnabled.Should().BeFalse();
            options.EnqueueEnabled.Should().BeTrue();
            options.Routes.Single().TenantId.Should().Be(id);
            options.Routes.Single().Policy.Should().Be(EmailPolicy.Required);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task EveryTenantGetsATurnEvenWithPermanentBacklog()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using NotificationsDbContext db = new(new DbContextOptionsBuilder<NotificationsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        TenantRotation rotation = new();
        TenantId[] owners = Enumerable.Range(0, 107).Select(_ => TenantId.New()).ToArray();
        foreach (TenantId owner in owners)
        {
            db.EmailOperations.Add(new(owner, Guid.NewGuid(), "InquirySubmitted", DateTimeOffset.UtcNow));
        }
        await db.SaveChangesAsync(ct);
        IQueryable<TenantId> due = db.EmailOperations.IgnoreQueryFilters().Select(o => o.TenantId);
        List<TenantId> seen = [];
        for (int i = 0; i < 11; i++)
        {
            TenantId[] batch = await rotation.NextAsync(due, ct);
            batch.Length.Should().BeLessThanOrEqualTo(10);
            seen.AddRange(batch);
        }
        seen.Should().BeEquivalentTo(owners);
    }

    [Fact]
    public async Task SharedCapacityRejectsOverflowBeforeCallingTheProvider()
    {
        TaskCompletionSource<TransportResult> sink = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int calls = 0;
        Task<TransportResult> Schedule() => NotificationMetrics.SubmitAsync("shared-email", "v1", () =>
        {
            calls++;
            return sink.Task;
        });

        Task<TransportResult>[] admitted = [Schedule(), Schedule(), Schedule(), Schedule()];
        try
        {
            TransportResult overflow = await Schedule().WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            overflow.Status.Should().Be(DeliveryStatus.Blocked);
            calls.Should().Be(4);
        }
        finally
        {
            sink.SetResult(new(DeliveryStatus.Accepted));
            await Task.WhenAll(admitted);
        }
        (await Schedule()).Status.Should().Be(DeliveryStatus.Accepted);
        calls.Should().Be(5);
    }

    [Fact]
    public void OperationsAlertsAreBoundedAndRearmOnRecovery()
    {
        using NotificationHealthWorker health = new(Substitute.For<IDbContextFactory<NotificationsDbContext>>(),
            TimeProvider.System, NullLogger<NotificationHealthWorker>.Instance);
        NotificationHealthWorker.Sample[] samples =
        [
            new("sms", "rev", "pending", 4, 0, DateTimeOffset.UtcNow.AddMinutes(-3)),
            new("push", "rev", "rejected", 1, 0, null),
            new("email", "rev", "unknown", 1, 0, null),
            new("email", "rev", "accepted", 12, 0, null)
        ];
        health.CheckAlerts(samples).Select(a => a.Outcome).Should().Equal("overdue", "rejected", "unknown");
        health.CheckAlerts(samples).Should().BeEmpty();
        health.CheckAlerts([]).Should().BeEmpty();
        health.CheckAlerts(samples).Should().HaveCount(3);
    }

    [Fact]
    public void AlertStreamTracksIncidentOnsetAndQueueFreshness()
    {
        const string marker = "private@example.org";
        TimeProvider clock = Substitute.For<TimeProvider>();
        DateTimeOffset start = DateTimeOffset.UtcNow;
        clock.GetUtcNow().Returns(start);
        using NotificationHealthWorker health = new(Substitute.For<IDbContextFactory<NotificationsDbContext>>(),
            clock, NullLogger<NotificationHealthWorker>.Instance);
        List<string> alerts = [];
        using MeterListener listener = new();
        listener.InstrumentPublished = (instrument, target) =>
        {
            if (instrument.Name == "wallow.notifications.alerts")
            {
                target.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((_, count, tags, _) =>
        {
            count.Should().Be(1);
            Dictionary<string, object?> fields = tags.ToArray().ToDictionary(t => t.Key, t => t.Value);
            fields.Keys.Should().BeEquivalentTo(["channel", "route", "outcome"]);
            fields["route"].Should().Be(NotificationMetrics.Route(marker));
            alerts.Add((string)fields["outcome"]!);
        });
        listener.Start();
        NotificationHealthWorker.Sample[] snapshot =
        [
            new("email", marker, "pending", 1, 0, start.AddSeconds(-120)),
            new("sms", marker, "rejected", 1, 0, null),
            new("push", marker, "unknown", 1, 0, null)
        ];
        health.QueueReady().Should().Be(0);
        health.Publish(snapshot);
        health.Publish(snapshot);
        health.QueueReady().Should().Be(1);
        clock.GetUtcNow().Returns(start.AddMinutes(3));
        health.QueueReady().Should().Be(0);
        health.Publish([]);
        health.QueueReady().Should().Be(1);
        health.Publish(snapshot);
        alerts.Should().Equal("overdue", "rejected", "unknown", "overdue", "rejected", "unknown");
    }

    [Fact]
    public async Task SubmissionEmitsOnlySafeLabels()
    {
        const string marker = "sample@example.org";
        string route = NotificationMetrics.Route(marker);
        using MeterListener listener = new();
        listener.InstrumentPublished = (instrument, target) =>
        {
            if (instrument.Name == "wallow.notifications.submissions")
            {
                target.EnableMeasurementEvents(instrument);
            }
        };
        List<string> outcomes = [];
        listener.SetMeasurementEventCallback<long>((_, _, tags, _) =>
        {
            Dictionary<string, object?> fields = tags.ToArray().ToDictionary(t => t.Key, t => t.Value);
            if (Equals(fields["route"], route))
            {
                fields.Keys.Should().BeEquivalentTo(["channel", "route", "outcome"]);
                outcomes.Add((string)fields["outcome"]!);
            }
        });
        listener.Start();
        foreach (DeliveryStatus status in new[]
        {
            DeliveryStatus.Accepted, DeliveryStatus.Pending, DeliveryStatus.Unknown,
            DeliveryStatus.Suppressed, DeliveryStatus.Blocked
        })
        {
            await NotificationMetrics.SubmitAsync("email", marker, () => Task.FromResult(new TransportResult(status, marker)));
        }
        route.Should().NotContain(marker);
        outcomes.Should().Equal("accepted", "retry", "unknown", "suppressed", "rejected");
    }
}
