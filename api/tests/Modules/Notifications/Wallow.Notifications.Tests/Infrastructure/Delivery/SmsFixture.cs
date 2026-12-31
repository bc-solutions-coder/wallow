using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Wallow.Notifications.Application.Channels.Sms.Delivery;
using Wallow.Notifications.Domain.Channels.Sms.Entities;
using Wallow.Notifications.Domain.Channels.Sms.ValueObjects;
using Wallow.Notifications.Domain.Delivery;
using Wallow.Notifications.Domain.Preferences;
using Wallow.Notifications.Domain.Preferences.Entities;
using Wallow.Notifications.Infrastructure.Delivery;
using Wallow.Notifications.Infrastructure.Extensions;
using Wallow.Notifications.Infrastructure.Persistence;
using Wallow.Shared.Contracts.Identity.Events;
using Wallow.Shared.Kernel.Extensions;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Notifications.Tests.Infrastructure.Delivery;

internal sealed class SmsFixture : TimeProvider, IAsyncDisposable
{
    public const string Number = "+12025550123";
    public const string Welcome = "Welcome to Wallow! Your account is ready.";
    public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
    public override DateTimeOffset GetUtcNow() => Now;

    public TenantId Tenant { get; } = TenantId.New();
    public UserRegisteredEvent Registration { get; }
    public ServiceProvider Services { get; }
    public SmsRoute Route { get; }
    public ManagedSmsOptions Settings { get; }
    public Probe Transport { get; } = new();
    public AttemptObserver Observer { get; } = new();
    public Guid? Generation { get; set; } = Guid.NewGuid();
    public Func<Task>? OnVerification { get; set; }
    public SmsDispatchWorker Worker => Services.GetServices<IHostedService>().OfType<SmsDispatchWorker>().Single();

    public SmsFixture(bool postgres = false, bool verifier = true)
    {
        string? password = Environment.GetEnvironmentVariable("APPRISE_TEST_DB_PASSWORD");
        if (postgres)
        {
            ArgumentException.ThrowIfNullOrEmpty(password);
            ArgumentException.ThrowIfNullOrEmpty(Environment.GetEnvironmentVariable("APPRISE_TEST_SENDER_PASSWORD"));
        }
        Registration = new()
        {
            UserId = Guid.NewGuid(),
            TenantId = Tenant.Value,
            Email = "test@example.org",
            FirstName = "Synthetic",
            LastName = "User",
            OccurredAt = Now.UtcDateTime,
            PhoneNumber = Number
        };
        Route = new()
        {
            TenantId = Tenant.Value,
            Revision = "sms-v1",
            Enabled = true,
            From = "+12025550100",
            MaxSegments = 30,
            DailySegmentLimit = 60,
            Origin = postgres ? "http://apprise:8000" : "https://notify.example.org",
            ConfigurationKey = "wallowsms",
            Tag = "sms",
            Username = "wallow",
            Password = postgres ? Environment.GetEnvironmentVariable("APPRISE_TEST_SENDER_PASSWORD")! : "fixture"
        };
        IConfiguration config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:DefaultConnection"] = postgres
                ? $"Host=apprise-postgres;Database=wallow;Username=postgres;Password={password}"
                : "Host=unused"
        }).Build();
        IHostEnvironment environment = Substitute.For<IHostEnvironment>();
        environment.EnvironmentName.Returns(postgres ? "Testing" : "Production");
        ServiceCollection services = new();
        services.AddSingleton(environment);
        services.AddSingleton(config);
        services.AddLogging();
        services.AddSharedKernel();
        services.AddSingleton<TimeProvider>(this);
        services.ConfigureHttpClientDefaults(builder => builder.AddStandardResilienceHandler());
        services.AddNotificationsModule(config);
        services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
        if (verifier)
        {
            services.AddSingleton<IWelcomeSmsVerifier>(new Verifier(this));
        }
        if (!postgres)
        {
            services.AddSingleton<IDbContextFactory<NotificationsDbContext>>(new Factory(
                new DbContextOptionsBuilder<NotificationsDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString())
                    .AddInterceptors(Observer, new TenantSaveChangesInterceptor()).Options));
            services.AddHttpClient<AppriseClient>().ConfigurePrimaryHttpMessageHandler(() => Transport);
        }
        Services = services.BuildServiceProvider(validateScopes: true);
        Settings = Services.GetRequiredService<IOptionsMonitor<ManagedSmsOptions>>().CurrentValue;
        Settings.Routes.Add(Route);
        Settings.EnqueueEnabled = true;
        Settings.DispatchEnabled = true;
    }

    public NotificationsDbContext Open()
    {
        NotificationsDbContext db = Services.GetRequiredService<IDbContextFactory<NotificationsDbContext>>().CreateDbContext();
        db.SetTenant(Tenant);
        return db;
    }

    public async Task ConsentAsync(bool enabled = true, string number = Number)
    {
        await using NotificationsDbContext db = Open();
        db.SmsPreferences.Add(SmsPreference.Create(Tenant, Registration.UserId, PhoneNumber.Create(number), enabled));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    public async Task DisableAsync(string type)
    {
        await using NotificationsDbContext db = Open();
        db.ChannelPreferences.Add(ChannelPreference.Create(Registration.UserId, ChannelType.Sms, type, this, false));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    public async Task SubmitAsync(UserRegisteredEvent registration)
    {
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        using IDisposable binding = scope.ServiceProvider.GetRequiredService<ITenantContextFactory>().CreateScope(Tenant);
        await scope.ServiceProvider.GetRequiredService<IWelcomeSmsQueue>().ReceiveAsync(
            registration, Tenant.Value, TestContext.Current.CancellationToken);
    }

    public async Task<WelcomeSms> RunAsync(UserRegisteredEvent registration)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await Worker.RunOnceAsync(ct);
        await using NotificationsDbContext db = Open();
        return await db.WelcomeSms.SingleAsync(m => m.EventId == registration.EventId, ct);
    }

    public async ValueTask DisposeAsync()
    {
        await Services.DisposeAsync();
        Transport.Dispose();
    }

    private sealed class Verifier(SmsFixture fixture) : IWelcomeSmsVerifier
    {
        public async Task<Guid?> VerifyAsync(TenantId tenant, Guid eventId, DateTime occurredAt,
            Guid userId, string phone, CancellationToken cancellationToken)
        {
            if (fixture.OnVerification is { } action)
            {
                await action();
            }
            return tenant == fixture.Tenant && eventId != Guid.Empty && userId == fixture.Registration.UserId &&
                occurredAt == fixture.Registration.OccurredAt && AppriseSmsAdapter.IsNumber(phone) ? fixture.Generation : null;
        }
    }

    private sealed class Factory(DbContextOptions<NotificationsDbContext> options) : IDbContextFactory<NotificationsDbContext>
    {
        public NotificationsDbContext CreateDbContext() => new(options);
    }

    internal sealed class AttemptObserver : SaveChangesInterceptor
    {
        public Action? AfterAttempt { get; set; }

        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result,
            CancellationToken cancellationToken = default)
        {
            if (eventData.Context!.ChangeTracker.Entries<WelcomeSms>().Any(e => e.Entity.Status == DeliveryStatus.Dispatching))
            {
                AfterAttempt?.Invoke();
            }
            return ValueTask.FromResult(result);
        }
    }

    internal sealed class Probe : HttpMessageHandler
    {
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
        public List<string> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.Method.Should().Be(HttpMethod.Post);
            request.RequestUri!.AbsoluteUri.Should().Be("https://notify.example.org/notify/wallowsms");
            request.Headers.Authorization!.Scheme.Should().Be("Basic");
            request.Content!.Headers.ContentLength.Should().BeGreaterThan(0);
            Requests.Add(await request.Content.ReadAsStringAsync(cancellationToken));
            HttpResponseMessage response = new(Status)
            {
                Content = new StringContent("""{"error":null,"details":[]}""", Encoding.UTF8, "application/json")
            };
            response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(90));
            return response;
        }
    }
}
