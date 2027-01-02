using OpenIddict.Abstractions;
using Wallow.Identity.Application.DTOs;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Infrastructure.Extensions;

namespace Wallow.Identity.Infrastructure.Services;

public sealed class ClientTenantResolver(
    IOpenIddictApplicationManager applicationManager,
    IOrganizationService organizationService,
    IRegisteredClientRepository clients) : IClientTenantResolver
{
    public async Task<ClientTenantInfo?> ResolveAsync(string clientId, CancellationToken ct = default)
    {
        object? application = await applicationManager.FindByClientIdAsync(clientId, ct);
        if (application is null)
        {
            return null;
        }

        OpenIddictApplicationDescriptor descriptor = new();
        await applicationManager.PopulateAsync(descriptor, application, ct);

        string? tenantIdString = descriptor.GetTenantId();
        if (tenantIdString is null || !Guid.TryParse(tenantIdString, out Guid tenantId))
        {
            // Distinguish an existing unbound/invalidly bound client from a missing client.
            return new ClientTenantInfo(Guid.Empty, null);
        }

        RegisteredClient? registration = await clients.GetByClientIdAsync(clientId, ct);
        if (registration is null || registration.TenantId.Value != tenantId)
        {
            return null;
        }

        OrganizationDto? organization = await organizationService.GetOrganizationByIdAsync(tenantId, ct);

        return new ClientTenantInfo(tenantId, organization?.Name, registration.ProductId.Value);
    }
}
