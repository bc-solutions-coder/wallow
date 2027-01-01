using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Wallow.Notifications.Application.Channels.Push.Commands.SendPush;
using Wallow.Notifications.Application.Channels.Push.Commands.UpsertTenantPushConfig;
using Wallow.Notifications.Application.Channels.Push.Interfaces;
using Wallow.Notifications.Domain.Channels.Push;
using Wallow.Notifications.Domain.Channels.Push.Entities;
using Wallow.Notifications.Domain.Channels.Push.Enums;
using Wallow.Notifications.Domain.Delivery;
using Wallow.Notifications.Infrastructure.Delivery;
using Wallow.Notifications.Infrastructure.Extensions;
using Wallow.Notifications.Infrastructure.Persistence;
using Wallow.Shared.Contracts.Identity;
using Wallow.Shared.Kernel.Extensions;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;
using Wallow.Shared.Kernel.Results;
using Wallow.Shared.Kernel.Services;

namespace Wallow.Notifications.Tests.Infrastructure.Delivery;

internal sealed class PushFixture : TimeProvider, IAsyncDisposable
{
    public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
    public override DateTimeOffset GetUtcNow() => Now;

    public TenantId Tenant { get; } = TenantId.New();
    public UserId User { get; } = UserId.New();
    public bool ActiveMember { get; set; } = true;
    public ServiceProvider Services { get; }
    public ManagedPushOptions Settings { get; }
    public PushRoute Route { get; } = ApprisePushAdapterTests.Route(PushPlatform.Fcm);
    public Probe Transport { get; } = new();
    public Observer Attempts { get; } = new();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    public SendPushCommand Command => new(User, Tenant, "Test", "Private Body", "Alert", "/inbox") { OccurredAt = Now, Managed = true };
    public PushDispatchWorker Worker => Services.GetServices<IHostedService>().OfType<PushDispatchWorker>().Single();

    public PushFixture(bool postgres = false)
    {
        string? connection = postgres ? Environment.GetEnvironmentVariable("WALLOW_PUSH_POSTGRES") : "Host=unused";
        ArgumentException.ThrowIfNullOrEmpty(connection);
        IConfiguration config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:DefaultConnection"] = connection
        }).Build();
        IHostEnvironment environment = Substitute.For<IHostEnvironment>();
        environment.EnvironmentName.Returns("Testing");
        ICurrentUserService user = Substitute.For<ICurrentUserService>();
        user.GetCurrentUserId().Returns(User.Value);
        ServiceCollection services = new();
        services.AddSingleton(environment);
        services.AddSingleton(config);
        services.AddLogging();
        services.AddSharedKernel();
        services.AddSingleton<TimeProvider>(this);
        services.AddSingleton(user);
        IUserQueryService directory = Substitute.For<IUserQueryService>();
        directory.IsActiveMemberAsync(Tenant.Value, User.Value, Arg.Any<CancellationToken>()).Returns(_ => ActiveMember);
        services.AddSingleton(directory);
        services.ConfigureHttpClientDefaults(builder => builder.AddStandardResilienceHandler());
        services.AddNotificationsModule(config);
        services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
        services.AddHttpClient<AppriseClient>().ConfigurePrimaryHttpMessageHandler(() => Transport);
        services.AddHttpClient("Push_WebPush").ConfigurePrimaryHttpMessageHandler(() => Transport);
        if (!postgres)
        {
            services.AddSingleton<IDbContextFactory<NotificationsDbContext>>(new Factory(
                new DbContextOptionsBuilder<NotificationsDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString())
                    .AddInterceptors(Attempts, new TenantSaveChangesInterceptor()).Options));
        }
        Services = services.BuildServiceProvider(validateScopes: true);
        Settings = Services.GetRequiredService<IOptionsMonitor<ManagedPushOptions>>().CurrentValue;
        Route.TenantId = Tenant.Value;
        Route.Username = Route.ConfigurationKey = ApprisePushAdapter.ConfigurationId(Route);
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

    public async Task<T> BoundAsync<T>(Func<IServiceProvider, Task<T>> action)
    {
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        using IDisposable binding = scope.ServiceProvider.GetRequiredService<ITenantContextFactory>().CreateScope(Tenant);
        return await action(scope.ServiceProvider);
    }

    public Task<Result> QueueAsync(SendPushCommand command) =>
        BoundAsync(sp => sp.GetRequiredService<IManagedPushQueue>().EnqueueAsync(command, Ct));

    public Task<Result> ActivateAsync(string credentials = "apprise:mobile:v1") =>
        BoundAsync(sp => ActivatorUtilities.CreateInstance<UpsertTenantPushConfigHandler>(sp)
            .Handle(new(Tenant, PushPlatform.Fcm, credentials), Ct));

    public DeviceRegistration Native(string token = "sample:device") =>
        DeviceRegistration.Register(User, Tenant, PushPlatform.Fcm, token, Now);

    public async Task<DeviceRegistration> WebAsync()
    {
        WebPushPublicKey? key = await BoundAsync(sp => sp.GetRequiredService<IWebPushConfiguration>()
            .RotateAsync("mailto:push@example.org", Ct));
        using ECDiffieHellman pair = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        ECPoint point = pair.ExportParameters(false).Q;
        return DeviceRegistration.RegisterWebPush(User, Tenant,
            new("https://push.example.com/endpoint", new(Base64Url.EncodeToString([4, .. point.X!, .. point.Y!]),
                Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(16)))), key!.KeyId, Now);
    }

    public async Task AddAsync(params DeviceRegistration[] devices)
    {
        await using NotificationsDbContext db = Open();
        db.DeviceRegistrations.AddRange(devices);
        await db.SaveChangesAsync(Ct);
    }

    public async ValueTask DisposeAsync()
    {
        await Services.DisposeAsync();
        Transport.Dispose();
    }

    private sealed class Factory(DbContextOptions<NotificationsDbContext> options) : IDbContextFactory<NotificationsDbContext>
    {
        public NotificationsDbContext CreateDbContext() => new(options);
    }

    internal sealed class Observer : SaveChangesInterceptor
    {
        public Action? AfterAttempt { get; set; }

        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result,
            CancellationToken cancellationToken = default)
        {
            if (eventData.Context!.ChangeTracker.Entries<PushDelivery>()
                .Any(e => e.Entity.Status == DeliveryStatus.Dispatching))
            {
                AfterAttempt?.Invoke();
            }
            return ValueTask.FromResult(result);
        }
    }

    internal sealed class Probe : HttpMessageHandler
    {
        public Func<int, Task<HttpStatusCode>> Response { get; set; } = _ => Task.FromResult(HttpStatusCode.OK);
        public ConcurrentQueue<string> Requests { get; } = new();
        private int _calls;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Enqueue(request.RequestUri!.Host == "apprise"
                ? await request.Content!.ReadAsStringAsync(cancellationToken)
                : "WebPush");
            HttpResponseMessage response = new(await Response(Interlocked.Increment(ref _calls)))
            {
                Content = new StringContent("""{"error":null,"details":[]}""", Encoding.UTF8, "application/json")
            };
            response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(90));
            return response;
        }
    }
}
