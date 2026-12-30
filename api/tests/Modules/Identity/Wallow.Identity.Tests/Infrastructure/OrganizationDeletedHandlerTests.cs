using Microsoft.Extensions.Logging.Abstractions;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Domain.Identity;
using Wallow.Identity.Infrastructure.Handlers;
using Wallow.Shared.Contracts.Identity.Events;
using Wallow.Shared.Kernel.Identity;

namespace Wallow.Identity.Tests.Infrastructure;

public sealed class OrganizationDeletedHandlerTests
{
    private readonly IApiKeyRepository _repository = Substitute.For<IApiKeyRepository>();
    private readonly OrganizationDeletedHandler _handler;
    private readonly Guid _orgId = Guid.NewGuid();
    private readonly Guid _actorId = Guid.NewGuid();

    public OrganizationDeletedHandlerTests()
    {
        _handler = new OrganizationDeletedHandler(_repository, NullLogger<OrganizationDeletedHandler>.Instance);
    }

    [Fact]
    public async Task HandleAsync_UsesDeletedOrganizationAndRevokesOnlyOutstandingKeys()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ApiKey first = CreateKey();
        ApiKey second = CreateKey();
        ApiKey revoked = CreateKey();
        revoked.Revoke(_actorId, TimeProvider.System);
        _repository.ListByTenantAsync(_orgId, ct).Returns([first, revoked, second]);

        await _handler.HandleAsync(Deleted(), ct);

        _repository.Received(1).UseTenant(_orgId);
        await _repository.Received(1).RevokeAsync(first.Id, _orgId, _actorId, ct);
        await _repository.Received(1).RevokeAsync(second.Id, _orgId, _actorId, ct);
        await _repository.DidNotReceive().RevokeAsync(revoked.Id, _orgId, _actorId, ct);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HandleAsync_EmptyTenantOrRedelivery_DoesNotRevokeAgain(bool alreadyRevoked)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        List<ApiKey> rows = [];
        if (alreadyRevoked)
        {
            ApiKey key = CreateKey();
            key.Revoke(_actorId, TimeProvider.System);
            rows.Add(key);
        }
        _repository.ListByTenantAsync(_orgId, ct).Returns(rows);

        await _handler.HandleAsync(Deleted(), ct);

        await _repository.DidNotReceive().RevokeAsync(
            Arg.Any<ApiKeyId>(), Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    private ApiKey CreateKey()
    {
        Guid owner = Guid.NewGuid();
        return ApiKey.Create(TenantId.Create(_orgId), owner, Guid.NewGuid().ToString("N"),
            "Organization key", ["inquiries.read"], null, owner, TimeProvider.System);
    }

    private OrganizationDeletedEvent Deleted() => new()
    {
        OrganizationId = _orgId,
        TenantId = _orgId,
        OrganizationName = "Contoso",
        ActorId = _actorId,
        RecipientEmails = []
    };
}
