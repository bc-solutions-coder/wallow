using System.Data.Common;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute.Extensions;
using Wallow.Branding.Api.Contracts.Requests;
using Wallow.Branding.Api.Controllers;
using Wallow.Branding.Application;
using Wallow.Branding.Domain.Entities;
using Wallow.Branding.Infrastructure.Persistence;
using Wallow.Branding.Infrastructure.Repositories;
using Wallow.Branding.Infrastructure.Services;
using Wallow.Shared.Contracts.Identity;
using Wallow.Shared.Contracts.Storage;
using Wallow.Shared.Kernel.Configuration;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;
using Wallow.Tests.Common.Fixtures;
using Wolverine.EntityFrameworkCore;

namespace Wallow.Branding.Tests.Features.UpsertBranding;

[Trait("Category", "Integration")]
public sealed class LogoWriteTests(PostgresContainerFixture postgres) : IClassFixture<PostgresContainerFixture>, IDisposable
{
    private readonly Guid _orgId = Guid.NewGuid();
    private readonly string _clientId = $"portal-{Guid.NewGuid():N}";
    private readonly MemoryCache _cache = new(new MemoryCacheOptions());
    private readonly IStorageProvider _storage = Substitute.For<IStorageProvider>();
    private readonly Dictionary<string, byte[]> _objects = new(StringComparer.Ordinal);
    private readonly IDbContextOutbox _outbox = Substitute.For<IDbContextOutbox>();
    private static readonly byte[] _png = [0x89, 0x50, 0x4E, 0x47, 1, 2, 3, 4];
    private static readonly UpsertClientBrandingRequest _request = new("Portal", null, null);
    private string OldKey => $"client-logos/{_clientId}/old.png";
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => _cache.Dispose();

    [Fact]
    public async Task PartialUploadFailure_PreservesCommittedLogoAndRemovesPartialBytes()
    {
        await SeedAsync();
        await using BrandingDbContext db = Open();
        OrganizationClientBrandingController controller = Controller(db, () => throw new IOException("upload failed"));

        Func<Task> put = () => controller.UpsertBranding(_orgId, _clientId, _request, Logo(), Token);

        await put.Should().ThrowAsync<IOException>();
        (await StoredKeyAsync()).Should().Be(OldKey);
        _objects.Keys.Should().Equal(OldKey);
        await _outbox.DidNotReceive().FlushOutgoingMessagesAsync();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RejectedCommit_LeavesTheCommittedLogoReadable(bool delete)
    {
        await SeedAsync();
        await using BrandingDbContext db = Open(new CommitFailure(acknowledgementLost: false));
        OrganizationClientBrandingController controller = Controller(db);

        Func<Task> change = delete
            ? () => controller.DeleteLogo(_orgId, _clientId, Token)
            : () => controller.UpsertBranding(_orgId, _clientId, _request, Logo(), Token);

        await change.Should().ThrowAsync<InvalidOperationException>().WithMessage("commit rejected");
        (await StoredKeyAsync()).Should().Be(OldKey);
        _objects.Keys.Should().Equal(OldKey);
        await _outbox.DidNotReceive().FlushOutgoingMessagesAsync();
    }

    [Fact]
    public async Task RegistrationWinsInsert_ThenRetryFails_PreservesWinnersLogo()
    {
        await using BrandingDbContext db = Open(new CommitFailure(acknowledgementLost: false));
        await using BrandingDbContext setup = Open();
        await setup.Database.MigrateAsync(Token);
        OrganizationClientBrandingController controller = Controller(db, SeedAsync);

        Func<Task> put = () => controller.UpsertBranding(_orgId, _clientId, _request, Logo(), Token);

        await put.Should().ThrowAsync<InvalidOperationException>().WithMessage("commit rejected");
        (await StoredKeyAsync()).Should().Be(OldKey);
        _objects.Keys.Should().Equal(OldKey);
        await _outbox.DidNotReceive().FlushOutgoingMessagesAsync();
    }

    [Fact]
    public async Task ConcurrentReplacement_CleansTheActuallyReplacedLogo()
    {
        await SeedAsync();
        await using BrandingDbContext db = Open();
        OrganizationClientBrandingController controller = Controller(db, async () =>
        {
            await using BrandingDbContext concurrent = Open();
            ClientBranding winner = await concurrent.ClientBrandings.AsTracking()
                .SingleAsync(row => row.ClientId == _clientId, Token);
            string otherKey = $"client-logos/{_clientId}/other.png";
            _objects.Add(otherKey, [0x02]);
            winner.Update("Other", null, otherKey, null);
            await concurrent.SaveChangesAsync(Token);
            _objects.Remove(OldKey);
        });

        await controller.UpsertBranding(_orgId, _clientId, _request, Logo(), Token);

        string? current = await StoredKeyAsync();
        _objects.Keys.Should().Equal(current!);
        _objects[current!].Should().Equal(_png);
    }

    [Fact]
    public async Task OverlappingWriters_CommitThroughBothRepositories_KeepOnlyTheWinnerReadable()
    {
        await SeedAsync();
        await using BrandingDbContext first = Open();
        await using BrandingDbContext second = Open();
        TaskCompletionSource staged = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource resume = new(TaskCreationOptions.RunContinuationsAsynchronously);
        OrganizationClientBrandingController paused = Controller(first, () =>
        {
            staged.SetResult();
            return resume.Task.WaitAsync(TimeSpan.FromSeconds(30), Token);
        });

        Task change = paused.UpsertBranding(_orgId, _clientId, _request, Logo(), Token);
        await staged.Task.WaitAsync(TimeSpan.FromSeconds(30), Token);
        string? intermediate;
        try
        {
            OrganizationClientBrandingController other = Controller(second);
            await other.UpsertBranding(_orgId, _clientId, new("Other", null, null), Logo(), Token);
            intermediate = await StoredKeyAsync();
            intermediate.Should().NotBeNull().And.NotBe(OldKey);
            _objects[intermediate!].Should().Equal(_png);
        }
        finally
        {
            resume.SetResult();
        }

        await change;
        string? current = await StoredKeyAsync();
        current.Should().NotBeNull().And.NotBe(intermediate);
        _objects.Keys.Should().Equal(current!);
        _objects[current!].Should().Equal(_png);
        await _outbox.Received(2).FlushOutgoingMessagesAsync();
    }

    [Fact]
    public async Task RequestCanceledAfterCommit_RetainsTheCommittedObject()
    {
        await SeedAsync();
        using CancellationTokenSource request = CancellationTokenSource.CreateLinkedTokenSource(Token);
        await using BrandingDbContext db = Open(new AfterCommit(async () =>
        {
            await request.CancelAsync();
            request.Token.ThrowIfCancellationRequested();
        }));
        OrganizationClientBrandingController controller = Controller(db);

        Func<Task> change = () => controller.UpsertBranding(_orgId, _clientId, _request, Logo(), request.Token);

        await change.Should().ThrowAsync<OperationCanceledException>();
        string? current = await StoredKeyAsync();
        current.Should().NotBeNull().And.NotBe(OldKey);
        _objects.Keys.Should().Equal(current!);
        _objects[current!].Should().Equal(_png);
    }

    [Fact]
    public async Task TimeoutAfterCommit_DoesNotRetryOverAnotherWritersWinningKey()
    {
        await SeedAsync();
        string winningKey = $"client-logos/{_clientId}/winner.png";
        int commits = 0;
        await using BrandingDbContext db = Open(new AfterCommit(async () =>
        {
            if (++commits > 1)
            {
                return;
            }

            // Another request finishes before our connection reports a lost acknowledgement.
            await using BrandingDbContext concurrent = Open();
            ClientBranding row = await concurrent.ClientBrandings.AsTracking()
                .SingleAsync(item => item.ClientId == _clientId, Token);
            string replaced = row.LogoStorageKey!;
            _objects[winningKey] = [0x02];
            row.Update("Winner", null, winningKey, null);
            await concurrent.SaveChangesAsync(Token);
            _objects.Remove(replaced);
            throw new TimeoutException("commit timed out");
        }));
        OrganizationClientBrandingController controller = Controller(db);

        Func<Task> put = () => controller.UpsertBranding(_orgId, _clientId, _request, Logo(), Token);

        await put.Should().ThrowAsync<TimeoutException>().WithMessage("commit timed out");
        commits.Should().Be(1);
        (await StoredKeyAsync()).Should().Be(winningKey);
        _objects.Keys.Should().Equal(winningKey);
    }

    [Fact]
    public async Task LostCommitAcknowledgement_RechecksCommittedKeyAndEvictsOldCacheEntry()
    {
        await SeedAsync();
        await using BrandingDbContext db = Open(new CommitFailure(acknowledgementLost: true));
        OrganizationClientBrandingController controller = Controller(db);
        await controller.GetBranding(_orgId, _clientId, Token);

        Func<Task> put = () => controller.UpsertBranding(_orgId, _clientId, _request, Logo(), Token);

        await put.Should().ThrowAsync<InvalidOperationException>().WithMessage("commit acknowledgement lost");
        string? current = await StoredKeyAsync();
        current.Should().NotBeNull().And.NotBe(OldKey);
        _objects[current!].Should().Equal(_png);
        _cache.TryGetValue($"client-branding:{_clientId}", out _).Should().BeFalse();
        _objects.Keys.Should().Equal(current!);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TransientDeleteFailure_RetriesAfterCommitAndEviction(bool delete)
    {
        await SeedAsync();
        await using BrandingDbContext db = Open();
        OrganizationClientBrandingController controller = Controller(db);
        await controller.GetBranding(_orgId, _clientId, Token);
        int attempts = 0;
        _storage.Configure().DeleteAsync(OldKey, Arg.Any<CancellationToken>()).Returns(async call =>
        {
            (await StoredKeyAsync()).Should().NotBe(OldKey);
            _cache.TryGetValue($"client-branding:{_clientId}", out _).Should().BeFalse();
            if (++attempts == 1)
            {
                throw new IOException("storage unavailable");
            }

            _objects.Remove(OldKey);
        });

        if (delete)
        {
            (await controller.DeleteLogo(_orgId, _clientId, Token)).Should().BeOfType<NoContentResult>();
            (await StoredKeyAsync()).Should().BeNull();
            _objects.Should().BeEmpty();
        }
        else
        {
            (await controller.UpsertBranding(_orgId, _clientId, _request, Logo(), Token))
                .Result.Should().BeOfType<OkObjectResult>();
            _objects[(await StoredKeyAsync())!].Should().Equal(_png);
        }

        attempts.Should().Be(2);
        _objects.Should().NotContainKey(OldKey);
        await _outbox.Received(1).FlushOutgoingMessagesAsync();
    }

    private BrandingDbContext Open(params IInterceptor[] interceptors)
    {
        DbContextOptions<BrandingDbContext> options = new DbContextOptionsBuilder<BrandingDbContext>()
            .UseNpgsql(postgres.ConnectionString, options => options.EnableRetryOnFailure(1, TimeSpan.Zero, null))
            .AddInterceptors(new TenantSaveChangesInterceptor())
            .AddInterceptors(interceptors)
            .Options;
        BrandingDbContext db = new(options);
        db.SetTenant(TenantId.Create(_orgId));
        return db;
    }

    private async Task SeedAsync()
    {
        await using BrandingDbContext db = Open();
        await db.Database.MigrateAsync(Token);
        db.Database.HasPendingModelChanges().Should().BeFalse();
        db.ClientBrandings.Add(ClientBranding.Create(_clientId, "Registered", logoStorageKey: OldKey));
        await db.SaveChangesAsync(Token);
        _objects.Add(OldKey, [0x01]);
    }

    private async Task<string?> StoredKeyAsync()
    {
        await using BrandingDbContext db = Open();
        return await db.ClientBrandings
            .Where(row => row.ClientId == _clientId)
            .Select(row => row.LogoStorageKey)
            .SingleAsync(Token);
    }

    private static FormFile Logo() => new(new MemoryStream(_png), 0, _png.Length, "logo", "logo.png")
    {
        Headers = new HeaderDictionary(),
        ContentType = "image/png",
    };

    private OrganizationClientBrandingController Controller(BrandingDbContext db, Func<Task>? afterUpload = null)
    {
        _storage.Configure().UploadAsync(Arg.Any<Stream>(), Arg.Any<string>(), "image/png", Arg.Any<CancellationToken>())
            .Returns(async call =>
            {
                using MemoryStream bytes = new();
                await call.Arg<Stream>().CopyToAsync(bytes, Token);
                _objects.Add(call.ArgAt<string>(1), bytes.ToArray());
                if (afterUpload is not null)
                {
                    await afterUpload();
                }

                return "uploaded";
            });
        _storage.Configure().DeleteAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            _objects.Remove(call.Arg<string>());
            return Task.CompletedTask;
        });
        _storage.GetPresignedUrlAsync(Arg.Any<string>(), Arg.Any<TimeSpan>(), false, Arg.Any<CancellationToken>())
            .Returns(call => call.Arg<string>());

        ITenantContext tenant = Substitute.For<ITenantContext>();
        tenant.TenantId.Returns(TenantId.Create(_orgId));
        IOrganizationClientDirectory directory = Substitute.For<IOrganizationClientDirectory>();
        directory.FindAsync(_orgId, _clientId, Arg.Any<CancellationToken>())
            .Returns(new OrganizationClientInfo(_clientId, _orgId, OrganizationClientKind.Application));
        ClientBrandingRepository repository = new(db, _outbox);
        ClientLogoStorage logos = new(NullLogger<ClientLogoStorage>.Instance, _storage);
        ClientBrandingService service = new(repository, logos, _cache);
        BrandingWrite completion = new(repository, service, logos, NullLogger<BrandingWrite>.Instance);
        return new OrganizationClientBrandingController(
            new UpsertBrandingWorkflow(repository, logos, completion, TimeProvider.System), service,
            new DeleteLogoWorkflow(repository, logos, completion, TimeProvider.System), directory, tenant,
            Options.Create(new ForkBrandingOptions()))
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", Guid.NewGuid().ToString())], "test")),
                },
            },
        };
    }

    private sealed class AfterCommit(Func<Task> callback) : DbTransactionInterceptor
    {
        public override Task TransactionCommittedAsync(
            DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default) =>
            callback();
    }

    private sealed class CommitFailure(bool acknowledgementLost) : DbTransactionInterceptor
    {
        public override ValueTask<InterceptionResult> TransactionCommittingAsync(
            DbTransaction transaction, TransactionEventData eventData, InterceptionResult result,
            CancellationToken cancellationToken = default) =>
            acknowledgementLost ? ValueTask.FromResult(result) : throw new InvalidOperationException("commit rejected");

        public override Task TransactionCommittedAsync(
            DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("commit acknowledgement lost");
    }
}
