using System.Data.Common;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Wallow.Identity.Api.Contracts.Responses;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Infrastructure.Persistence;
using Wallow.Shared.Kernel.Identity;
using Wallow.Tests.Common.Factories;

namespace Wallow.Api.Tests.Integration.Identity;

[Collection(nameof(ApiIntegrationTestCollection))]
[Trait("Category", "Integration")]
[Trait("Category", "CrossTenant")]
public sealed class ApiKeyIssuanceTests(WallowApiFactory factory)
{
    private const string Keys = "/v1/identity/auth/keys";

    [Theory]
    [InlineData(false, HttpStatusCode.Unauthorized)]
    [InlineData(true, HttpStatusCode.Forbidden)]
    public async Task KeyManagementRequiresPermission(bool authenticated, HttpStatusCode expected)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using HttpClient client = factory.CreateClient();
        if (authenticated)
        {
            client.DefaultRequestHeaders.Add("Authorization", "Bearer test-token");
            client.DefaultRequestHeaders.Add("X-Test-User-Id", Guid.NewGuid().ToString());
            client.DefaultRequestHeaders.Add("X-Test-Tenant-Id", Guid.NewGuid().ToString());
            client.DefaultRequestHeaders.Add("X-Test-Roles", "user");
        }

        using HttpResponseMessage create = await client.PostAsJsonAsync(Keys, new { name = "Denied" }, ct);
        using HttpResponseMessage list = await client.GetAsync(Keys, ct);
        using HttpResponseMessage revoke = await client.DeleteAsync($"{Keys}/{Guid.NewGuid()}", ct);
        create.StatusCode.Should().Be(expected);
        list.StatusCode.Should().Be(expected);
        revoke.StatusCode.Should().Be(expected);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task LastSlotIsSharedByOwnerAcrossOrganizations(bool sameOwner, bool sameTenant)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid owner = Guid.NewGuid();
        Guid tenant = Guid.NewGuid();
        IssuanceGate gate = new();
        using WebApplicationFactory<Program> host = WithLimit(gate);
        using HttpClient first = Admin(host, owner, tenant);
        using HttpClient second = Admin(host, sameOwner ? owner : Guid.NewGuid(), sameTenant ? tenant : Guid.NewGuid());

        HttpResponseMessage[] responses = await Task.WhenAll(
            first.PostAsJsonAsync(Keys, new { name = "First" }, ct),
            second.PostAsJsonAsync(Keys, new { name = "Second" }, ct));
        using HttpResponseMessage left = responses[0];
        using HttpResponseMessage right = responses[1];
        gate.Arrivals.Should().Be(2);
        responses.Select(response => response.StatusCode).Should().BeEquivalentTo(
            [HttpStatusCode.Created, sameOwner ? HttpStatusCode.UnprocessableEntity : HttpStatusCode.Created]);

        if (sameOwner)
        {
            HttpResponseMessage denied = responses.Single(response => response.StatusCode == HttpStatusCode.UnprocessableEntity);
            JsonElement problem = await denied.Content.ReadFromJsonAsync<JsonElement>(ct);
            problem.GetProperty("code").GetString().Should().Be("ApiKeys.LimitReached");
            problem.TryGetProperty("apiKey", out _).Should().BeFalse();
        }

        for (int i = 0; i < responses.Length; i++)
        {
            HttpClient client = i == 0 ? first : second;
            ApiKeyResponse[]? visible = await client.GetFromJsonAsync<ApiKeyResponse[]>(Keys, ct);
            if (responses[i].StatusCode == HttpStatusCode.Created)
            {
                responses[i].Headers.Location!.AbsolutePath.Should().Be(Keys);
                ApiKeyCreatedResponse? created = await responses[i].Content.ReadFromJsonAsync<ApiKeyCreatedResponse>(ct);
                created!.ApiKey.Should().StartWith("sk_live_");
                visible.Should().ContainSingle().Which.KeyId.Should().Be(created.KeyId);
            }
            else if (!sameTenant)
            {
                visible.Should().BeEmpty();
            }
        }
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task RetryOrLostAcknowledgementKeepsTheOriginalCredential(bool http, bool committed)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid owner = Guid.NewGuid();
        Guid tenant = Guid.NewGuid();
        CommitFault fault = new(committed);
        using WebApplicationFactory<Program> host = WithLimit(fault);
        string keyId;
        string secret;
        if (http)
        {
            using HttpClient client = Admin(host, owner, tenant);
            using HttpResponseMessage response = await client.PostAsJsonAsync(Keys, new { name = "HTTP" }, ct);
            response.StatusCode.Should().Be(HttpStatusCode.Created);
            ApiKeyCreatedResponse? created = await response.Content.ReadFromJsonAsync<ApiKeyCreatedResponse>(ct);
            keyId = created!.KeyId;
            secret = created.ApiKey;
        }
        else
        {
            await using AsyncServiceScope scope = host.Services.CreateAsyncScope();
            ApiKeyCreateResult issued = await Issuer(scope, tenant).CreateApiKeyAsync("Direct", owner, tenant, ct: ct);
            issued.Success.Should().BeTrue();
            keyId = issued.KeyId!;
            secret = issued.ApiKey!;
        }

        fault.Attempts.Should().HaveCount(committed ? 1 : 2).And.OnlyContain(id => id == keyId);
        await using AsyncServiceScope fresh = host.Services.CreateAsyncScope();
        IApiKeyService service = Issuer(fresh, tenant);
        (await service.ListApiKeysAsync(owner, tenant, ct)).Should().ContainSingle().Which.KeyId.Should().Be(keyId);
        (await service.ValidateApiKeyAsync(secret, ct)).KeyId.Should().Be(keyId);
    }

    [Fact]
    public async Task CancellingOneIssuanceReleasesItsLockWithoutBlockingAnUnrelatedOwner()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid owner = Guid.NewGuid();
        Guid tenant = Guid.NewGuid();
        PauseAtCommit pause = new(owner);
        using WebApplicationFactory<Program> host = WithLimit(pause);
        await using AsyncServiceScope first = host.Services.CreateAsyncScope();
        await using AsyncServiceScope second = host.Services.CreateAsyncScope();
        IApiKeyService issuer = Issuer(first, tenant);
        IApiKeyService other = Issuer(second, tenant);

        using CancellationTokenSource source = CancellationTokenSource.CreateLinkedTokenSource(ct);
        source.CancelAfter(TimeSpan.FromSeconds(40));
        Task<ApiKeyCreateResult> pending = issuer.CreateApiKeyAsync("Cancelled", owner, tenant, ct: source.Token);
        try
        {
            await pause.Started.Task.WaitAsync(TimeSpan.FromSeconds(20), ct);
            ApiKeyCreateResult unrelated = await other.CreateApiKeyAsync("Other", Guid.NewGuid(), tenant, ct: ct)
                .WaitAsync(TimeSpan.FromSeconds(15), ct);
            unrelated.Success.Should().BeTrue();
        }
        finally
        {
            await source.CancelAsync();
        }

        Func<Task> operation = () => pending;
        await operation.Should().ThrowAsync<OperationCanceledException>();
        (await first.ServiceProvider.GetRequiredService<IdentityDbContext>().SaveChangesAsync(ct)).Should().Be(0);
        (await other.GetApiKeyCountAsync(owner, ct)).Should().Be(0);
        (await other.CreateApiKeyAsync("Replacement", owner, tenant, ct: ct)).Success.Should().BeTrue();
    }

    private sealed class PauseAtCommit(Guid owner) : DbTransactionInterceptor
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<InterceptionResult> TransactionCommittingAsync(
            DbTransaction transaction, TransactionEventData eventData, InterceptionResult result,
            CancellationToken cancellationToken = default)
        {
            if (eventData.Context?.ChangeTracker.Entries<ApiKey>().Any(entry => entry.Entity.OwnerId == owner) == true &&
                Started.TrySetResult())
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }

            return result;
        }
    }

    private static IApiKeyService Issuer(AsyncServiceScope scope, Guid tenant)
    {
        IApiKeyService service = scope.ServiceProvider.GetRequiredService<IApiKeyService>();
        scope.ServiceProvider.GetRequiredService<IdentityDbContext>().SetTenant(TenantId.Create(tenant));
        return service;
    }

    private sealed class CommitFault(bool committed) : DbTransactionInterceptor
    {
        public List<string> Attempts { get; } = [];

        public override ValueTask<InterceptionResult> TransactionCommittingAsync(
            DbTransaction transaction, TransactionEventData eventData, InterceptionResult result,
            CancellationToken cancellationToken = default)
        {
            ApiKey? key = eventData.Context?.ChangeTracker.Entries<ApiKey>()
                .SingleOrDefault(entry => entry.State == EntityState.Added)?.Entity;
            if (key is not null)
            {
                Attempts.Add(key.Id.Value.ToString());
                if (!committed && Attempts.Count == 1)
                {
                    throw new TimeoutException("Interrupted before commit");
                }
            }

            return new(result);
        }

        public override Task TransactionCommittedAsync(
            DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default) =>
            committed && Attempts.Count == 1 && eventData.Context?.ChangeTracker.HasChanges() == true
                ? throw new TimeoutException("Commit acknowledgement lost")
                : Task.CompletedTask;
    }

    private WebApplicationFactory<Program> WithLimit(IInterceptor gate) =>
        factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
                new Dictionary<string, string?> { ["ApiKeys:MaxPerUser"] = "1" }));
            builder.ConfigureTestServices(services =>
                services.ConfigureDbContext<IdentityDbContext>(options => options.AddInterceptors(gate), ServiceLifetime.Singleton));
        });

    private static HttpClient Admin(WebApplicationFactory<Program> host, Guid owner, Guid tenant)
    {
        HttpClient client = host.CreateClient();
        client.DefaultRequestHeaders.Add("Authorization", "Bearer test-token");
        client.DefaultRequestHeaders.Add("X-Test-User-Id", owner.ToString());
        client.DefaultRequestHeaders.Add("X-Test-Tenant-Id", tenant.ToString());
        client.DefaultRequestHeaders.Add("X-Test-Roles", "admin");
        return client;
    }

    private sealed class IssuanceGate : DbCommandInterceptor
    {
        private readonly TaskCompletionSource _bothReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _arrivals;
        public int Arrivals => _arrivals;

        // Both requests reach PostgreSQL before either takes the lock. A barrier after
        // the protected count would deadlock the correctly serialized implementation.
        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("pg_advisory_xact_lock", StringComparison.Ordinal))
            {
                if (Interlocked.Increment(ref _arrivals) == 2)
                {
                    _bothReady.TrySetResult();
                }

                await _bothReady.Task.WaitAsync(TimeSpan.FromSeconds(20), cancellationToken);
            }

            return result;
        }
    }
}
