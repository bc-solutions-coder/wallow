using System.Text.Json;
using OpenIddict.Abstractions;
using Wallow.Identity.Application.DTOs;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Domain.Enums;
using Wallow.Identity.Infrastructure.Services;
using Wallow.Shared.Kernel.Identity;

namespace Wallow.Identity.Tests.Infrastructure;

/// <summary>
/// Checks client tenant IDs and organization names resolved for claim construction.
/// </summary>
public sealed class OrgClaimEmissionSourceTests
{
    private readonly IOpenIddictApplicationManager _applicationManager = Substitute.For<IOpenIddictApplicationManager>();
    private readonly IOrganizationService _organizationService = Substitute.For<IOrganizationService>();
    private readonly IRegisteredClientRepository _clients = Substitute.For<IRegisteredClientRepository>();
    private readonly ClientTenantResolver _sut;

    public OrgClaimEmissionSourceTests()
    {
        _sut = new ClientTenantResolver(_applicationManager, _organizationService, _clients);
    }

    [Fact]
    public async Task ResolvedTenant_ProvidesOrgIdAndOrgNameClaimSources()
    {
        Guid orgId = Guid.NewGuid();
        const string clientId = "org-scoped-client";
        object application = new();

        _applicationManager.FindByClientIdAsync(clientId, Arg.Any<CancellationToken>())
            .Returns(application);
        await _applicationManager.PopulateAsync(
            Arg.Do<OpenIddictApplicationDescriptor>(descriptor =>
                descriptor.Properties["tenant_id"] = JsonSerializer.SerializeToElement(orgId.ToString())),
            application,
            Arg.Any<CancellationToken>());
        RegisteredClient registration = RegisteredClient.Create(clientId, TenantId.Create(orgId), ProductId.New(),
            "Test", RegisteredClientKind.Application, Guid.NewGuid(), TimeProvider.System);
        _clients.GetByClientIdAsync(clientId, Arg.Any<CancellationToken>()).Returns(registration);
        _organizationService.GetOrganizationByIdAsync(orgId, Arg.Any<CancellationToken>())
            .Returns(new OrganizationDto(orgId, "Contoso", null, 3));

        ClientTenantInfo? tenantInfo = await _sut.ResolveAsync(clientId, TestContext.Current.CancellationToken);

        tenantInfo.Should().NotBeNull();


        string orgIdClaim = tenantInfo!.TenantId.ToString();
        string? orgNameClaim = tenantInfo.TenantName;

        orgIdClaim.Should().Be(orgId.ToString());
        orgNameClaim.Should().Be("Contoso");
    }

    [Fact]
    public async Task ResolvedTenantWithoutName_OmitsOrgNameClaim()
    {
        Guid orgId = Guid.NewGuid();
        const string clientId = "nameless-org-client";
        object application = new();

        _applicationManager.FindByClientIdAsync(clientId, Arg.Any<CancellationToken>())
            .Returns(application);
        await _applicationManager.PopulateAsync(
            Arg.Do<OpenIddictApplicationDescriptor>(descriptor =>
                descriptor.Properties["tenant_id"] = JsonSerializer.SerializeToElement(orgId.ToString())),
            application,
            Arg.Any<CancellationToken>());
        RegisteredClient registration = RegisteredClient.Create(clientId, TenantId.Create(orgId), ProductId.New(),
            "Test", RegisteredClientKind.Application, Guid.NewGuid(), TimeProvider.System);
        _clients.GetByClientIdAsync(clientId, Arg.Any<CancellationToken>()).Returns(registration);
        _organizationService.GetOrganizationByIdAsync(orgId, Arg.Any<CancellationToken>())
            .Returns((OrganizationDto?)null);

        ClientTenantInfo? tenantInfo = await _sut.ResolveAsync(clientId, TestContext.Current.CancellationToken);

        tenantInfo.Should().NotBeNull();
        tenantInfo!.TenantId.Should().Be(orgId);

        tenantInfo.TenantName.Should().BeNull();
    }
}
