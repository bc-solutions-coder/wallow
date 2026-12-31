using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Notifications.Domain.Channels.Email.Entities;
using Wallow.Notifications.Domain.Channels.Email.Enums;
using Wallow.Notifications.Infrastructure.Delivery;
using Wallow.Notifications.Infrastructure.Extensions;
using Wallow.Notifications.Infrastructure.Persistence;
using Wallow.Shared.Contracts.Identity;
using Wallow.Shared.Contracts.Inquiries;
using Wallow.Shared.Contracts.Inquiries.Events;
using Wallow.Shared.Kernel.Extensions;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Notifications.Tests.Infrastructure.Delivery;

public sealed partial class ManagedEmailTests : IAsyncDisposable
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class AttemptInterceptor : SaveChangesInterceptor
    {
        public Action? AfterAttempt { get; set; }

        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result,
            CancellationToken cancellationToken = default)
        {
            if (eventData.Context!.ChangeTracker.Entries<EmailMessage>().Any(e => e.Entity.Status == EmailStatus.Dispatching))
            {
                AfterAttempt?.Invoke();
            }
            return ValueTask.FromResult(result);
        }
    }

    private sealed class Factory(DbContextOptions<NotificationsDbContext> options) : IDbContextFactory<NotificationsDbContext>
    {
        public NotificationsDbContext CreateDbContext() => new(options);
    }

    private sealed class Transport : HttpMessageHandler
    {
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
        public string Body { get; set; } = """{"error":null,"details":[]}""";
        public string? FailRecipient { get; set; }
        public List<string> Sent { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.Method.Should().Be(HttpMethod.Post);
            request.RequestUri!.AbsoluteUri.Should().Be("https://notify.example.org/notify/tenant1");
            request.Headers.Authorization!.Scheme.Should().Be("Basic");
            request.Content!.Headers.ContentLength.Should().BeGreaterThan(0);
            Sent.Add(await request.Content.ReadAsStringAsync(cancellationToken));
            if (FailRecipient is not null && Sent[^1].Contains(FailRecipient, StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.UnprocessableEntity);
            }
            if (Status == HttpStatusCode.RequestTimeout)
            {
                throw new TaskCanceledException();
            }
            HttpResponseMessage response = new(Status) { Content = new StringContent(Body, Encoding.UTF8, "application/json") };
            response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(90));
            return response;
        }
    }

    private readonly Clock _clock = new();
    private readonly AttemptInterceptor _commit = new();
    private readonly Transport _transport = new();
    private readonly ServiceProvider _services;
    private readonly ManagedEmailOptions _settings;
    private readonly IIdentityMailReader _identity = Substitute.For<IIdentityMailReader>();
    private readonly IInquiryStatusReader _reader = Substitute.For<IInquiryStatusReader>();
    private readonly ManagedEmail _request;
    private readonly EmailRoute _route = new()
    {
        TenantId = Guid.NewGuid(),
        Purpose = "status",
        Policy = EmailPolicy.Guest,
        SenderProfile = "notices",
        Revision = "v1",
        Enabled = true,
        Origin = "https://notify.example.org",
        ConfigurationKey = "tenant1",
        Tag = "email",
        Username = "sender",
        Password = "fixture"
    };

    public ManagedEmailTests()
    {
        _request = new(TenantId.Create(_route.TenantId), Guid.NewGuid(), _clock.Now, _route.Purpose,
            _route.SenderProfile, EmailPolicy.Guest, null, [new("Guest+Case@example.org")], "Hello", "<p>Hello</p>");
        IConfiguration config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:DefaultConnection"] = "Host=unused"
        }).Build();
        ServiceCollection services = new();
        services.AddSingleton(config);
        services.AddSingleton(_reader);
        services.AddSingleton(_identity);
        services.AddLogging();
        services.AddSingleton(Substitute.For<IHostEnvironment>());
        services.AddSharedKernel();
        services.AddSingleton<TimeProvider>(_clock);
        services.ConfigureHttpClientDefaults(builder => builder.AddStandardResilienceHandler());
        services.AddNotificationsModule(config);
        services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
        services.AddSingleton<IDbContextFactory<NotificationsDbContext>>(new Factory(
            new DbContextOptionsBuilder<NotificationsDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString())
                .AddInterceptors(_commit, new TenantSaveChangesInterceptor()).Options));
        services.AddHttpClient<AppriseClient>().ConfigurePrimaryHttpMessageHandler(() => _transport);
        _services = services.BuildServiceProvider(validateScopes: true);
        _settings = _services.GetRequiredService<IOptionsMonitor<ManagedEmailOptions>>().CurrentValue;
        _settings.Routes.Add(_route);
        _settings.EnqueueEnabled = true;
        _settings.DispatchEnabled = true;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InquiryLink_UsesAccountIdentityAndNeverRedirects(bool replaced)
    {
        Guid user = Guid.NewGuid();
        InquiryStatusChangedEvent change = new()
        {
            TenantId = _route.TenantId,
            InquiryId = Guid.NewGuid(),
            OldStatus = "New",
            NewStatus = "Reviewed",
            OccurredAt = _clock.Now.UtcDateTime,
            ChangedAt = _clock.Now.UtcDateTime,
            SubmitterId = user.ToString().ToUpperInvariant(),
            SubmitterEmail = "Guest+Case@example.org"
        };
        _route.Policy = EmailPolicy.Preference;
        _route.Purpose = InquiryStatusEmail.Purpose;
        _route.NotificationType = InquiryStatusEmail.Purpose;
        _route.SenderProfile = InquiryStatusEmail.SenderProfile;
        _reader.FindAsync(change.TenantId, change.EventId, Arg.Any<CancellationToken>())
            .Returns(new InquiryStatusReceipt(change, user.ToString()));
        ManagedEmail request = InquiryStatusEmail.Create(change);
        (await SubmitAsync(request)).Destinations.Should().Equal(EmailStatus.Pending);

        if (replaced)
        {
            _reader.FindAsync(change.TenantId, change.EventId, Arg.Any<CancellationToken>())
                .Returns(new InquiryStatusReceipt(change, Guid.NewGuid().ToString()));
        }

        EmailMessage result = await RunAsync();
        result.Status.Should().Be(replaced ? EmailStatus.Suppressed : EmailStatus.Accepted);
        _transport.Sent.Should().HaveCount(replaced ? 0 : 1);
    }

    private async Task<EmailSubmission> SubmitAsync(ManagedEmail request)
    {
        await using AsyncServiceScope scope = _services.CreateAsyncScope();
        using IDisposable binding = scope.ServiceProvider.GetRequiredService<ITenantContextFactory>().CreateScope(_request.TenantId);
        return await scope.ServiceProvider.GetRequiredService<IManagedEmailQueue>().EnqueueAsync(request, TestContext.Current.CancellationToken);
    }

    private async Task<EmailMessage> RunAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        EmailDispatchWorker worker = _services.GetServices<IHostedService>().OfType<EmailDispatchWorker>().Single();
        await worker.RunOnceAsync(ct);
        await using NotificationsDbContext db = _services.GetRequiredService<IDbContextFactory<NotificationsDbContext>>().CreateDbContext();
        db.SetTenant(_request.TenantId);
        return await db.EmailMessages.SingleAsync(ct);
    }

    [Theory]
    [InlineData("new@example.org,copy@example.org")]
    [InlineData("user@example.org\r\nBcc:copy@example.org")]
    [InlineData("a@example.c")]
    [InlineData("Name <user@example.org>")]
    [InlineData("a@example.org|b@example.org")]
    public async Task InvalidMailbox_FailsBeforeDispatch(string address)
    {
        (await SubmitAsync(_request with { Destinations = [new(address)] })).Status.Should().Be(SubmissionStatus.Invalid);
        _transport.Sent.Should().BeEmpty();
    }

    [Fact]
    public async Task InvalidInputs_DoNotAuthorizeDelivery()
    {
        (await SubmitAsync(_request with { Subject = "Hi\nBcc:" })).Status.Should().Be(SubmissionStatus.Invalid);
        (await SubmitAsync(_request with { TenantId = TenantId.New() })).Status.Should().Be(SubmissionStatus.Blocked);
        (await SubmitAsync(_request with { SenderProfile = "admin" })).Status.Should().Be(SubmissionStatus.Blocked);
        _route.Tag = "all";
        (await SubmitAsync(_request)).Status.Should().Be(SubmissionStatus.Blocked);
        _route.Tag = "_bad";
        (await SubmitAsync(_request)).Status.Should().Be(SubmissionStatus.Blocked);
        _route.Tag = "email";
        _route.ConfigurationKey = "bad.id";
        (await SubmitAsync(_request)).Status.Should().Be(SubmissionStatus.Blocked);
        _route.ConfigurationKey = "tenant1";
        _route.Origin = "http://apprise:8000";
        (await SubmitAsync(_request)).Status.Should().Be(SubmissionStatus.Blocked);
        _route.Origin = "https://notify.example.org";
        _settings.Routes.Add(_route);
        (await SubmitAsync(_request)).Status.Should().Be(SubmissionStatus.Blocked);
        _transport.Sent.Should().BeEmpty();
    }

    [Theory]
    [InlineData(200, EmailStatus.Accepted)]
    [InlineData(204, EmailStatus.Unknown)]
    [InlineData(307, EmailStatus.Unknown)]
    [InlineData(401, EmailStatus.Blocked)]
    [InlineData(413, EmailStatus.Failed)]
    [InlineData(408, EmailStatus.Unknown)]
    [InlineData(424, EmailStatus.Unknown)]
    [InlineData(429, EmailStatus.Unknown)]
    [InlineData(503, EmailStatus.Unknown)]
    public async Task OnlyConfirmedAcceptanceSucceeds(int status, EmailStatus expected)
    {
        _transport.Status = (HttpStatusCode)status;
        (await SubmitAsync(_request)).Status.Should().Be(SubmissionStatus.Recorded);
        (await RunAsync()).Status.Should().Be(expected);
        _clock.Now = _clock.Now.AddDays(1);
        (await RunAsync()).Status.Should().Be(expected);
        using JsonDocument json = JsonDocument.Parse(_transport.Sent.Should().ContainSingle().Which);
        json.RootElement.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(["tag", "template", "title", "body", "format"]);
        json.RootElement.GetProperty("template").EnumerateObject().Single().Value.GetString().Should().Be("Guest+Case@example.org");
    }

    [Theory]
    [InlineData("not-json")]
    [InlineData("{}")]
    [InlineData("""{"error":null,"details":[null]}""")]
    [InlineData("""{"error":"a private diagnostic","details":[]}""")]
    public async Task MalformedAcknowledgement_IsNeverRetried(string response)
    {
        _transport.Body = response;
        await SubmitAsync(_request);
        EmailMessage message = await RunAsync();
        message.Status.Should().Be(EmailStatus.Unknown);
        message.FailureReason.Should().NotContain(response);
        _transport.Sent.Should().ContainSingle();
    }

    [Fact]
    public async Task OversizedAcknowledgement_IsUnknown()
    {
        _transport.Body = """{"error":null,"details":[]}""" + new string(' ', 17000);
        await SubmitAsync(_request);
        (await RunAsync()).Status.Should().Be(EmailStatus.Unknown);
    }

    [Theory]
    [InlineData("pause", EmailStatus.Pending)]
    [InlineData("expiry", EmailStatus.Suppressed)]
    [InlineData("replace", EmailStatus.Blocked)]
    [InlineData("lease", EmailStatus.Unknown)]
    public async Task DelayDuringCommit_CannotSendStaleWork(string change, EmailStatus expected)
    {
        _commit.AfterAttempt = () =>
        {
            switch (change)
            {
                case "pause": _settings.DispatchEnabled = false; break;
                case "expiry": _clock.Now = _clock.Now.AddSeconds(45); break;
                case "replace": _route.Revision = "v2"; break;
                case "lease": _clock.Now = _clock.Now.AddMinutes(2); break;
            }
        };
        await SubmitAsync(_request with { ExpiresAt = _clock.Now.AddSeconds(30) });
        (await RunAsync()).Status.Should().Be(expected);
        _transport.Sent.Should().BeEmpty();
    }

    [Fact]
    public async Task TrustedThrottle_HonorsRetryAfterAndCapsAttempts()
    {
        _route.RejectsBeforeSendOn429 = true;
        _transport.Status = HttpStatusCode.TooManyRequests;
        await SubmitAsync(_request);
        (await RunAsync()).DueAt.Should().Be(_clock.Now.AddSeconds(90));
        _clock.Now = _clock.Now.AddSeconds(89);
        (await RunAsync()).RetryCount.Should().Be(1);
        _clock.Now = _clock.Now.AddSeconds(1);
        (await RunAsync()).DueAt.Should().Be(_clock.Now.AddSeconds(120));
        _clock.Now = _clock.Now.AddSeconds(120);
        (await RunAsync()).Status.Should().Be(EmailStatus.Failed);
        (await RunAsync()).RetryCount.Should().Be(3);
        _transport.Sent.Should().HaveCount(3);
    }

    public async ValueTask DisposeAsync()
    {
        await _services.DisposeAsync();
        _transport.Dispose();
    }
}
