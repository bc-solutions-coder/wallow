using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute.ExceptionExtensions;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Domain.Identity;
using Wallow.Identity.Domain.Policies.CreateApiKey;
using Wallow.Identity.Infrastructure.Services;
using Wallow.Shared.Kernel.Identity;

namespace Wallow.Identity.Tests.Infrastructure;

public sealed class ApiKeyServiceTests
{
    private const string Credential = "sk_live_test";
    private readonly IApiKeyRepository _repository = Substitute.For<IApiKeyRepository>();
    private readonly FakeTimeProvider _clock = new();
    private readonly Guid _owner = Guid.NewGuid();
    private readonly TenantId _tenant = TenantId.New();
    private readonly ApiKeyService _service;

    public ApiKeyServiceTests()
    {
        _service = new ApiKeyService(_repository, _clock, NullLogger<ApiKeyService>.Instance);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CreateAndValidate_PersistHashAndReturnTheSameKeyIdentity(bool expiring)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ApiKey? saved = null;
        _repository.TryAddAsync(Arg.Do<ApiKey>(key => saved = key), ct).Returns(new ApiKeyQuotaDecision(true, 10));
        string[]? scopes = expiring ? ["inquiries.read", "inquiries.write"] : null;
        DateTimeOffset? expiry = expiring ? _clock.GetUtcNow().AddDays(1) : null;

        ApiKeyCreateResult issued = await _service.CreateApiKeyAsync("Report", _owner, _tenant.Value, scopes, expiry, ct);

        issued.Success.Should().BeTrue();
        issued.ApiKey.Should().StartWith("sk_live_");
        issued.ToString().Should().NotContain(issued.ApiKey!);
        issued.Prefix.Should().Be(issued.ApiKey![..16]);
        saved.Should().NotBeNull();
        saved!.HashedKey.Should().NotBeNullOrEmpty().And.NotBe(issued.ApiKey);
        saved.Prefix.Should().Be(issued.Prefix);
        saved.DisplayName.Should().Be("Report");
        saved.TenantId.Should().Be(_tenant);
        saved.OwnerId.Should().Be(_owner);
        saved.CreatedBy.Should().Be(_owner);
        saved.Id.Value.ToString().Should().Be(issued.KeyId);
        saved.ExpiresAt.Should().Be(expiry);
        saved.Scopes.Should().Equal(scopes ?? []);

        _repository.GetByHashAsync(saved.HashedKey, ct).Returns(saved);
        _repository.TryRecordUsageAsync(saved.Id, ct).Returns(true);
        ApiKeyValidationResult validated = await _service.ValidateApiKeyAsync(issued.ApiKey!, ct);

        validated.IsValid.Should().BeTrue();
        validated.KeyId.Should().Be(issued.KeyId);
        validated.UserId.Should().Be(_owner);
        validated.TenantId.Should().Be(_tenant.Value);
        validated.Scopes.Should().Equal(scopes ?? []);
        _repository.Received(1).UseTenant(_tenant.Value);
        await _repository.Received(1).TryRecordUsageAsync(saved.Id, ct);
    }

    [Fact]
    public async Task Create_WhenAtLimit_ReturnsNoIdentityOrCredential()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        _repository.TryAddAsync(Arg.Any<ApiKey>(), ct).Returns(new ApiKeyQuotaDecision(false, 2));
        ApiKeyCreateResult result = await _service.CreateApiKeyAsync("Report", _owner, _tenant.Value, ct: ct);

        result.Failure.Should().Be(ApiKeyCreationFailure.LimitReached);
        result.Success.Should().BeFalse();
        result.KeyId.Should().BeNull();
        result.ApiKey.Should().BeNull();
        result.Prefix.Should().BeNull();
    }

    [Fact]
    public async Task Create_WhenPersistenceFails_ReturnsNoCredential()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        _repository.TryAddAsync(Arg.Any<ApiKey>(), ct).ThrowsAsync(new InvalidOperationException("Database unavailable"));

        ApiKeyCreateResult issued = await _service.CreateApiKeyAsync("Report", _owner, _tenant.Value, ct: ct);

        issued.Success.Should().BeFalse();
        issued.Error.Should().NotBeNullOrEmpty();
        issued.ApiKey.Should().BeNull();
        issued.KeyId.Should().BeNull();
        issued.Prefix.Should().BeNull();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("other_prefix")]
    public async Task Validate_MalformedCredential_SkipsLookup(string? credential)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        (await _service.ValidateApiKeyAsync(credential!, ct)).IsValid.Should().BeFalse();
        await _repository.DidNotReceive().GetByHashAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("expired")]
    [InlineData("revoked")]
    [InlineData("expires-now")]
    public async Task Validate_InactiveOrUnusableRow_RejectsWithoutRecordingUsage(string state)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ApiKey? row = state switch
        {
            "unknown" => null,
            "expired" => CreateRow(expiry: _clock.GetUtcNow().AddMinutes(-1)),
            "expires-now" => CreateRow(expiry: _clock.GetUtcNow()),
            _ => CreateRow(),
        };
        if (state == "revoked")
        {
            row!.Revoke(_owner, _clock);
        }
        _repository.GetByHashAsync(Arg.Any<string>(), ct).Returns(row);

        ApiKeyValidationResult result = await _service.ValidateApiKeyAsync(Credential, ct);

        result.IsValid.Should().BeFalse();
        await _repository.Received(1).GetByHashAsync(Arg.Any<string>(), ct);
        await _repository.DidNotReceive().TryRecordUsageAsync(Arg.Any<ApiKeyId>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Validate_KeyBecameInactiveAfterLookup_RejectsCredential()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ApiKey key = CreateRow();
        _repository.GetByHashAsync(Arg.Any<string>(), ct).Returns(key);
        _repository.TryRecordUsageAsync(key.Id, ct).Returns(false);

        ApiKeyValidationResult result = await _service.ValidateApiKeyAsync(Credential, ct);

        result.IsValid.Should().BeFalse();
        await _repository.Received(1).TryRecordUsageAsync(key.Id, ct);
    }

    [Fact]
    public async Task Create_WhenPersistenceIsCancelled_PropagatesCancellation()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        _repository.TryAddAsync(Arg.Any<ApiKey>(), ct).ThrowsAsync(new OperationCanceledException(ct));

        Func<Task> issue = () => _service.CreateApiKeyAsync("Report", _owner, _tenant.Value, ct: ct);

        await issue.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task List_PreservesRepositoryOrderAndIncludesExpiredUnrevokedRows()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ApiKey expired = CreateRow(expiry: _clock.GetUtcNow().AddMinutes(-1));
        _clock.Advance(TimeSpan.FromMinutes(1));
        ApiKey revoked = CreateRow();
        revoked.Revoke(_owner, _clock);
        ApiKey active = CreateRow(expiry: _clock.GetUtcNow().AddDays(2));
        _repository.ListByOwnerAsync(_owner, _tenant.Value, ct).Returns([active, revoked, expired]);

        IReadOnlyList<ApiKeyMetadata> listed = await _service.ListApiKeysAsync(_owner, _tenant.Value, ct);

        listed.Select(key => key.KeyId).Should().Equal(active.Id.Value.ToString(), expired.Id.Value.ToString());
        listed[0].Name.Should().Be(active.DisplayName);
        listed[0].TenantId.Should().Be(_tenant.Value);
        listed[0].UserId.Should().Be(_owner);
        listed[0].Scopes.Should().Equal(active.Scopes);
        listed[0].ExpiresAt.Should().Be(active.ExpiresAt);
        listed[0].LastUsedAt.Should().BeNull();
    }

    [Fact]
    public async Task ListAndCount_DistinguishEmptyResultsFromPersistenceFailures()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        _repository.ListByOwnerAsync(_owner, _tenant.Value, ct).Returns([]);
        _repository.CountActiveByOwnerAsync(_owner, ct).Returns(3);
        (await _service.ListApiKeysAsync(_owner, _tenant.Value, ct)).Should().BeEmpty();
        (await _service.GetApiKeyCountAsync(_owner, ct)).Should().Be(3);

        _repository.ListByOwnerAsync(_owner, _tenant.Value, ct).ThrowsAsync(new InvalidOperationException());
        _repository.CountActiveByOwnerAsync(_owner, ct).ThrowsAsync(new InvalidOperationException());
        Func<Task> list = () => _service.ListApiKeysAsync(_owner, _tenant.Value, ct);
        Func<Task> count = () => _service.GetApiKeyCountAsync(_owner, ct);
        await list.Should().ThrowAsync<InvalidOperationException>();
        await count.Should().ThrowAsync<InvalidOperationException>();
    }

    [Theory]
    [InlineData("malformed")]
    [InlineData("missing")]
    [InlineData("another-owner")]
    public async Task Revoke_RejectsInvalidOrUnownedKeysWithoutWriting(string state)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ApiKey key = CreateRow(owner: Guid.NewGuid());
        string keyId = state == "malformed" ? "bad-id" : key.Id.Value.ToString();
        if (state == "another-owner")
        {
            _repository.GetByIdAsync(key.Id, ct).Returns(key);
        }

        (await _service.RevokeApiKeyAsync(keyId, _owner, ct)).Should().BeFalse();

        await _repository.DidNotReceive().RevokeAsync(
            Arg.Any<ApiKeyId>(), Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Revoke_OwnedKey_IsIdempotent()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ApiKey key = CreateRow();
        string keyId = key.Id.Value.ToString();
        _repository.GetByIdAsync(key.Id, ct).Returns(key);

        (await _service.RevokeApiKeyAsync(keyId, _owner, ct)).Should().BeTrue();
        key.Revoke(_owner, _clock);
        (await _service.RevokeApiKeyAsync(keyId, _owner, ct)).Should().BeTrue();

        await _repository.Received(1).RevokeAsync(key.Id, _tenant.Value, _owner, ct);
    }

    private ApiKey CreateRow(Guid? owner = null, DateTimeOffset? expiry = null) =>
        ApiKey.Create(_tenant, owner ?? _owner, Guid.NewGuid().ToString("N"),
            "Report", ["inquiries.read"], expiry, _owner, _clock);
}
