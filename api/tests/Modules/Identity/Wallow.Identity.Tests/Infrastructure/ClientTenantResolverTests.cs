using System.Text.Json;
using OpenIddict.Abstractions;
using Wallow.Identity.Application.DTOs;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Domain.Enums;
using Wallow.Identity.Infrastructure.Services;
using Wallow.Shared.Kernel.Identity;

namespace Wallow.Identity.Tests.Infrastructure;

public sealed class ClientTenantResolverTests
{
    private readonly IOpenIddictApplicationManager _applicationManager;
    private readonly IOrganizationService _organizationService;
    private readonly IRegisteredClientRepository _clients = Substitute.For<IRegisteredClientRepository>();
    private readonly ClientTenantResolver _sut;

    public ClientTenantResolverTests()
    {
        _applicationManager = Substitute.For<IOpenIddictApplicationManager>();
        _organizationService = Substitute.For<IOrganizationService>();
        _sut = new ClientTenantResolver(_applicationManager, _organizationService, _clients);
    }

    [Fact]
    public async Task ResolveAsync_WithValidClientAndTenant_ReturnsClientTenantInfo()
    {
        Guid tenantId = Guid.NewGuid();
        string clientId = "test-client";
        object application = new object();

        _applicationManager.FindByClientIdAsync(clientId, Arg.Any<CancellationToken>())
            .Returns(application);

        await _applicationManager.PopulateAsync(
            Arg.Do<OpenIddictApplicationDescriptor>(descriptor =>
            {
                descriptor.Properties["tenant_id"] = JsonSerializer.SerializeToElement(tenantId.ToString());
            }),
            application,
            Arg.Any<CancellationToken>());

        RegisteredClient registration = RegisteredClient.Create(clientId, TenantId.Create(tenantId), ProductId.New(),
            "Test", RegisteredClientKind.Application, Guid.NewGuid(), TimeProvider.System);
        _clients.GetByClientIdAsync(clientId, Arg.Any<CancellationToken>()).Returns(registration);
        _organizationService.GetOrganizationByIdAsync(tenantId, Arg.Any<CancellationToken>())
            .Returns(new OrganizationDto(tenantId, "Acme Corp", null, 5));

        ClientTenantInfo? result = await _sut.ResolveAsync(clientId, TestContext.Current.CancellationToken);

        result.Should().NotBeNull();
        result!.TenantId.Should().Be(tenantId);
        result.ProductId.Should().Be(registration.ProductId.Value);
        _clients.GetByClientIdAsync(clientId, Arg.Any<CancellationToken>()).Returns((RegisteredClient?)null);
        (await _sut.ResolveAsync(clientId, TestContext.Current.CancellationToken)).Should().BeNull();
        result.TenantName.Should().Be("Acme Corp");
    }

    [Fact]
    public async Task ResolveAsync_WithUnknownClient_ReturnsNull()
    {
        _applicationManager.FindByClientIdAsync("unknown-client", Arg.Any<CancellationToken>())
            .Returns((object?)null);

        ClientTenantInfo? result = await _sut.ResolveAsync("unknown-client", TestContext.Current.CancellationToken);

        result.Should().BeNull();
    }

    [Fact]
    public async Task ResolveAsync_WithClientWithoutTenant_ReturnsEmptyTenant()
    {
        string clientId = "no-tenant-client";
        object application = new object();

        _applicationManager.FindByClientIdAsync(clientId, Arg.Any<CancellationToken>())
            .Returns(application);

        // PopulateAsync leaves descriptor with no tenant_id property
        await _applicationManager.PopulateAsync(
            Arg.Any<OpenIddictApplicationDescriptor>(),
            application,
            Arg.Any<CancellationToken>());

        ClientTenantInfo? result = await _sut.ResolveAsync(clientId, TestContext.Current.CancellationToken);

        result.Should().NotBeNull();
        result!.TenantId.Should().Be(Guid.Empty);
        result.TenantName.Should().BeNull();
    }
}
