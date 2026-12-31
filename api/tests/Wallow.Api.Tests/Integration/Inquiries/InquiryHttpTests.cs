using System.Data.Common;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Wallow.Inquiries.Api.Contracts;
using Wallow.Inquiries.Domain.Errors;
using Wallow.Inquiries.Infrastructure.Persistence;
using Wallow.Notifications.Infrastructure.Persistence;
using Wallow.Shared.Contracts.Inquiries.Events;
using Wallow.Tests.Common.Factories;
using Wolverine;
using Wolverine.Tracking;

namespace Wallow.Api.Tests.Integration.Inquiries;

[Collection(nameof(ApiIntegrationTestCollection))]
[Trait("Category", "Integration")]
public sealed partial class InquiryHttpTests(WallowApiFactory factory)
{
    private const string Root = "/v1/inquiries";

    [Theory]
    [InlineData("GET", "")]
    [InlineData("GET", "/submitted")]
    [InlineData("GET", "/summaries")]
    [InlineData("GET", "/submitted/summaries")]
    [InlineData("GET", "/{id}")]
    [InlineData("GET", "/{id}/comments")]
    [InlineData("POST", "")]
    [InlineData("PATCH", "/{id}/status")]
    [InlineData("POST", "/{id}/comments")]
    public async Task AnonymousRequestsAreChallenged(string method, string path)
    {
        using HttpClient client = factory.CreateClient();
        using HttpRequestMessage request = new(new HttpMethod(method), Root + path.Replace("{id}", Guid.NewGuid().ToString(), StringComparison.Ordinal));
        using HttpResponseMessage response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task SubmitterAndReaderSeeOnlyTheirPermittedRowsAndComments()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid tenant = Guid.NewGuid();
        Guid ownerId = Guid.NewGuid();
        using HttpClient owner = Client(tenant, ownerId, "user");
        using HttpClient staff = Client(tenant, Guid.NewGuid(), "admin");
        using HttpClient other = Client(tenant, Guid.NewGuid(), "user");
        using HttpClient foreign = Client(Guid.NewGuid(), ownerId, "admin");

        Guid id = await SubmitAsync(owner, ownerId, ct);
        string item = $"{Root}/{id}";
        string comments = $"{item}/comments";
        (await owner.GetAsync(Root, ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await owner.GetAsync(item, ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await other.GetAsync(item, ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await other.GetAsync(comments, ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await foreign.GetAsync(item, ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await foreign.GetFromJsonAsync<InquiryResponse[]>(Root, ct)).Should().BeEmpty();
        (await other.GetFromJsonAsync<InquiryResponse[]>(Root + "/submitted", ct)).Should().BeEmpty();
        (await owner.GetFromJsonAsync<InquiryResponse[]>(Root + "/submitted", ct)).Should().ContainSingle(x => x.Id == id);
        (await staff.GetFromJsonAsync<InquiryResponse[]>(Root + "?status=unknown", ct)).Should().ContainSingle(x => x.Id == id);

        foreach (bool isInternal in new[] { false, true })
        {
            using HttpResponseMessage response = await staff.PostAsJsonAsync(comments,
                new AddInquiryCommentRequest(isInternal ? "private" : "public", isInternal), ct);
            response.StatusCode.Should().Be(HttpStatusCode.Created);
            InquiryCommentCreatedResponse? created = await response.Content.ReadFromJsonAsync<InquiryCommentCreatedResponse>(ct);
            response.Headers.Location!.OriginalString.Should().Be($"{id}/comments/{created!.Id}");
        }

        (await owner.GetFromJsonAsync<InquiryCommentResponse[]>(comments, ct)).Should().ContainSingle(x => x.Content == "public");
        (await staff.GetFromJsonAsync<InquiryCommentResponse[]>(comments, ct))!.Select(x => x.Content).Should().Equal("public", "private");
        (await foreign.GetFromJsonAsync<InquiryCommentResponse[]>(comments, ct)).Should().BeEmpty();
        using HttpResponseMessage denied = await foreign.PostAsJsonAsync(comments, new AddInquiryCommentRequest("Denied", false), ct);
        denied.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task StatusChangesCheckTenantAndValidateTransitions()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid tenant = Guid.NewGuid();
        Guid user = Guid.NewGuid();
        using HttpClient client = Client(tenant, user, "admin");
        using HttpClient foreign = Client(Guid.NewGuid(), user, "admin");
        Guid id = await SubmitAsync(client, user, ct);
        string path = $"{Root}/{id}/status";
        UpdateInquiryStatusRequest change = new("Reviewed");
        (await foreign.PatchAsJsonAsync(path, change, ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await client.PatchAsJsonAsync(path, change, ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.GetFromJsonAsync<InquiryResponse[]>(Root + "?status=New", ct)).Should().BeEmpty();
        using HttpResponseMessage repeat = await client.PatchAsJsonAsync(path, change, ct);
        repeat.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await repeat.Content.ReadAsStringAsync(ct)).Should().Contain(InquiriesErrors.InvalidStatusTransition.Code);
    }

    [Theory]
    [InlineData("Reviewed", false)]
    [InlineData("Reviewed", true)]
    [InlineData("Contacted", false)]
    [InlineData("Contacted", true)]
    public async Task CompetingStatusChangesPublishOnlyTheCommittedTransition(string competingStatus, bool transientFailure)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        StatusRace race = new(transientFailure);
        await using WebApplicationFactory<Program> host = factory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services => services.ConfigureDbContext<InquiriesDbContext>(
                options => options.AddInterceptors(race), ServiceLifetime.Singleton)));
        Guid user = Guid.NewGuid();
        using HttpClient client = Client(Guid.NewGuid(), user, "admin", host);
        Guid id = await SubmitAsync(client, user, ct);
        race.InquiryId = id;

        async Task<(HttpStatusCode Status, string Body)> ChangeAsync(string status)
        {
            using HttpResponseMessage response = await client.PatchAsJsonAsync(
                $"{Root}/{id}/status", new UpdateInquiryStatusRequest(status), ct);
            return (response.StatusCode, await response.Content.ReadAsStringAsync(ct));
        }

        (HttpStatusCode Status, string Body)[] responses = [];
        ITrackedSession session = await host.Services.TrackActivity()
            .Timeout(TimeSpan.FromSeconds(60))
            .DoNotAssertOnExceptionsDetected() // The rejected transition raises a business rule exception.
            .ExecuteAndWaitAsync(async Task (IMessageContext _) =>
            {
                responses = await Task.WhenAll(ChangeAsync("Reviewed"), ChangeAsync(competingStatus));
            });

        race.BothRead.Should().BeTrue();
        race.FailureInjected.Should().Be(transientFailure);
        InquiryResponse? stored = await client.GetFromJsonAsync<InquiryResponse>($"{Root}/{id}", ct);
        stored!.Status.Should().Be("Reviewed");
        EnvelopeRecord[] deliveries = session.MessageSucceeded.RecordsInOrder()
            .Where(record => record.Message is InquiryStatusChangedEvent change && change.InquiryId == id)
            .ToArray();
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"Stored {stored.Status}, HTTP {responses[0].Status}/{responses[1].Status}, deliveries " +
            string.Join(", ", deliveries.Select(d => $"{((InquiryStatusChangedEvent)d.Message!).EventId} to {d.Envelope!.Destination}")));
        bool staleWriter = competingStatus == "Reviewed";
        HttpStatusCode rejected = staleWriter ? HttpStatusCode.Conflict : HttpStatusCode.UnprocessableEntity;
        responses.Select(response => response.Status).Should().BeEquivalentTo([HttpStatusCode.OK, rejected]);
        responses.Single(response => response.Status == rejected).Body.Should()
            .Contain(staleWriter ? InquiriesErrors.StatusConflict.Code : InquiriesErrors.InvalidStatusTransition.Code);
        deliveries.Select(record => record.Envelope!.Destination).Should().HaveCount(2).And.OnlyHaveUniqueItems();
        InquiryStatusChangedEvent[] facts = deliveries.Select(record => (InquiryStatusChangedEvent)record.Message!).ToArray();
        facts.Select(fact => fact.EventId).Distinct().Should().ContainSingle();
        facts.Should().OnlyContain(fact => fact.OldStatus == "New" && fact.NewStatus == "Reviewed");
    }

    private sealed class StatusRace(bool transientFailure) : DbCommandInterceptor
    {
        private readonly TaskCompletionSource _bothRead = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _reads;
        private int _failures;

        public Guid InquiryId { get; set; }
        public bool BothRead => _bothRead.Task.IsCompletedSuccessfully;
        public bool FailureInjected => _failures > 0;

        public override async ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command, CommandExecutedEventData eventData, DbDataReader result, CancellationToken cancellationToken = default)
        {
            if (InquiryId != Guid.Empty && eventData.CommandSource == CommandSource.LinqQuery &&
                command.Parameters.Cast<DbParameter>().Any(parameter => parameter.Value is Guid id && id == InquiryId))
            {
                // Neither handler may act until both PostgreSQL readers have observed New.
                if (Interlocked.Increment(ref _reads) == 2)
                {
                    _bothRead.TrySetResult();
                }

                await _bothRead.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
            }

            return result;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (transientFailure && _bothRead.Task.IsCompleted && eventData.CommandSource == CommandSource.SaveChanges &&
                Interlocked.CompareExchange(ref _failures, 1, 0) == 0)
            {
                throw new PostgresException("Simulated serialization failure", "ERROR", "ERROR", PostgresErrorCodes.SerializationFailure);
            }

            return new(result);
        }
    }

    [Fact]
    public Task HttpWritesPublishTheCommittedFactsInTheRequestTenant() => VerifyHttpWritesAsync(factory);

    [Theory]
    [InlineData(1, true)]  // Submit
    [InlineData(2, true)]  // Status
    [InlineData(3, true)]  // Comment
    [InlineData(2, false)] // Status rolled back before commit
    public async Task CommitTimeoutDoesNotDuplicateOrRejectSuccessfulWrites(int target, bool committed)
    {
        CommitTimeout fault = new(target, committed);
        await using WebApplicationFactory<Program> host = factory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services => services.ConfigureDbContext<InquiriesDbContext>(
                options => options.AddInterceptors(fault), ServiceLifetime.Singleton)));

        await VerifyHttpWritesAsync(host);
        fault.Attempts.Should().Be(committed ? 3 : 4);
    }

    [Fact]
    public async Task LostStatusAcknowledgementRecoversWithoutNotificationEnvelopes()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        CommitTimeout fault = new(2, committed: true);
        await using WebApplicationFactory<Program> host = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("FeatureManagement:Modules.Notifications", "false");
            builder.ConfigureTestServices(services => services.ConfigureDbContext<InquiriesDbContext>(
                options => options.AddInterceptors(fault), ServiceLifetime.Singleton));
        });
        Guid user = Guid.NewGuid();
        using HttpClient client = Client(Guid.NewGuid(), user, "admin", host);
        Guid id = await SubmitAsync(client, user, ct);
        string path = $"{Root}/{id}/status";
        UpdateInquiryStatusRequest change = new("Reviewed");

        (await client.PatchAsJsonAsync(path, change, ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.PatchAsJsonAsync(path, change, ct)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        fault.Attempts.Should().Be(2);
    }

    [Fact]
    public async Task UnavailableCommitProofDoesNotTriggerAnotherSubmission()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        CommitTimeout fault = new(1, committed: true);
        await using WebApplicationFactory<Program> host = factory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services => services.ConfigureDbContext<InquiriesDbContext>(
                options => options.AddInterceptors(fault, new UnavailableCommitProof()), ServiceLifetime.Singleton)));
        Guid user = Guid.NewGuid();
        using HttpClient client = Client(Guid.NewGuid(), user, "user", host);
        SubmitInquiryRequest body = new("Test", "test@example.com", "555-0100", null, "Web", "Flexible", "April", "Test request");

        using HttpResponseMessage response = await client.PostAsJsonAsync(Root, body, ct);
        response.IsSuccessStatusCode.Should().BeFalse();
        (await client.GetFromJsonAsync<InquiryResponse[]>(Root + "/submitted", ct)).Should().ContainSingle();
        fault.Attempts.Should().Be(1);
    }

    private sealed class UnavailableCommitProof : DbCommandInterceptor
    {
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default) =>
            command.CommandText.Contains("pg_xact_status(", StringComparison.Ordinal)
                ? throw new InvalidOperationException("Commit verification unavailable")
                : new(result);
    }

    private sealed class CommitTimeout(int target, bool committed) : DbTransactionInterceptor
    {
        public int Attempts { get; private set; }

        public override ValueTask<InterceptionResult> TransactionCommittingAsync(
            DbTransaction transaction, TransactionEventData eventData, InterceptionResult result,
            CancellationToken cancellationToken = default)
        {
            // Ignore the host's schema migration transactions.
            if (eventData.Context?.ChangeTracker.HasChanges() == true && ++Attempts == target && !committed)
            {
                throw new TimeoutException("Commit interrupted");
            }

            return new(result);
        }

        public override Task TransactionCommittedAsync(
            DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default) =>
            Attempts == target && committed ? throw new TimeoutException("Commit acknowledgement lost") : Task.CompletedTask;
    }

    private async Task VerifyHttpWritesAsync(WebApplicationFactory<Program> host)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid tenant = Guid.NewGuid();
        Guid owner = Guid.NewGuid();
        using HttpClient client = Client(tenant, owner, "user", host);
        using HttpClient staff = Client(tenant, Guid.NewGuid(), "admin", host);
        Guid id = default;
        ITrackedSession session = await host.Services.TrackActivity()
            .Timeout(TimeSpan.FromSeconds(60))
            .ExecuteAndWaitAsync(async Task (IMessageContext _) =>
            {
                id = await SubmitAsync(client, owner, ct);
                using HttpResponseMessage status = await staff.PatchAsJsonAsync(
                    $"{Root}/{id}/status", new UpdateInquiryStatusRequest("Reviewed"), ct);
                status.EnsureSuccessStatusCode();
                using HttpResponseMessage reply = await staff.PostAsJsonAsync(
                    $"{Root}/{id}/comments", new AddInquiryCommentRequest("Response", false), ct);
                reply.EnsureSuccessStatusCode();
            });

        (await client.GetFromJsonAsync<InquiryResponse[]>(Root + "/submitted", ct)).Should().HaveCount(1)
            .And.ContainSingle(row => row.Id == id);
        (await client.GetFromJsonAsync<InquiryCommentResponse[]>($"{Root}/{id}/comments", ct)).Should().ContainSingle();

        // A shared host can finish durable work from another HTTP test while this session is active.
        // Verify all eight envelopes for this inquiry, including their tenant headers.
        EnvelopeRecord[] deliveries = session.MessageSucceeded.RecordsInOrder()
            .Where(record => record.Message switch
            {
                InquirySubmittedEvent submitted => submitted.InquiryId == id,
                InquiryStatusChangedEvent changed => changed.InquiryId == id,
                InquiryCommentAddedEvent comment => comment.InquiryId == id,
                _ => false
            }).ToArray();
        deliveries.Select(record => record.Message).OfType<InquirySubmittedEvent>().Should().HaveCount(3);
        deliveries.Select(record => record.Message).OfType<InquiryStatusChangedEvent>().Should().HaveCount(2);
        deliveries.Select(record => record.Message).OfType<InquiryCommentAddedEvent>().Should()
            .HaveCount(3).And.OnlyContain(comment => comment.TenantId == tenant &&
                comment.SubmitterUserId == owner && comment.CommentContent == "Response");
        foreach (EnvelopeRecord delivery in deliveries)
        {
            delivery.Envelope!.Headers["X-Tenant-Id"].Should().Be(tenant.ToString(),
                $"{delivery.Envelope.Destination} must restore the tenant that committed inquiry {id}");
        }

        using IServiceScope scope = host.Services.CreateScope();
        NotificationsDbContext notifications = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
        Guid[] storedTenants = await notifications.Notifications.IgnoreQueryFilters()
            .Where(row => row.UserId == owner)
            .Select(row => row.TenantId.Value)
            .ToArrayAsync(ct);
        storedTenants.Should().Equal(tenant);
    }

    [Fact]
    public async Task DisablingInquiriesRemovesTheController()
    {
        using WebApplicationFactory<Program> host = factory.WithWebHostBuilder(builder =>
            builder.UseSetting("FeatureManagement:Modules.Inquiries", "false"));
        using HttpClient client = host.CreateClient();
        client.DefaultRequestHeaders.Add("Authorization", "Bearer test-token");
        using HttpResponseMessage response = await client.GetAsync(Root, TestContext.Current.CancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task SubmissionStillCommitsWithNotificationsDisabled()
    {
        using WebApplicationFactory<Program> host = factory.WithWebHostBuilder(builder =>
            builder.UseSetting("FeatureManagement:Modules.Notifications", "false"));
        using HttpClient client = host.CreateClient();
        Guid user = Guid.NewGuid();
        client.DefaultRequestHeaders.Add("Authorization", "Bearer test-token");
        client.DefaultRequestHeaders.Add("X-Test-User-Id", user.ToString());
        client.DefaultRequestHeaders.Add("X-Test-Roles", "user");
        Guid id = await SubmitAsync(client, user, TestContext.Current.CancellationToken);
        id.Should().NotBeEmpty();
    }

    private static async Task<Guid> SubmitAsync(HttpClient client, Guid user, CancellationToken ct)
    {
        SubmitInquiryRequest body = new("Test", "test@example.com", "555-0100", null, "Web", "Flexible", "April", "Test request");
        using HttpResponseMessage response = await client.PostAsJsonAsync(Root, body, ct);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        JsonElement row = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        row.GetProperty("status").GetString().Should().Be("New");
        row.GetProperty("submitterId").GetString().Should().Be(user.ToString());
        row.TryGetProperty("submitterIpAddress", out _).Should().BeFalse();
        return row.GetProperty("id").GetGuid();
    }

    private HttpClient Client(Guid tenantId, Guid userId, string role, WebApplicationFactory<Program>? host = null)
    {
        HttpClient client = (host ?? factory).CreateClient();
        client.DefaultRequestHeaders.Add("Authorization", "Bearer test-token");
        client.DefaultRequestHeaders.Add("X-Test-User-Id", userId.ToString());
        client.DefaultRequestHeaders.Add("X-Test-Tenant-Id", tenantId.ToString());
        client.DefaultRequestHeaders.Add("X-Test-Roles", role);
        return client;
    }
}
