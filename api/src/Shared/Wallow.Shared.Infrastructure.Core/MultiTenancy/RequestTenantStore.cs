using Finbuckle.MultiTenant.Abstractions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Wallow.Shared.Kernel.Extensions;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Shared.Infrastructure.Core.MultiTenancy;

internal sealed class RequestTenantStore : IMultiTenantStrategy, IMultiTenantStore<WallowTenantInfo, TenantId>
{
    private HttpContext? _request;

    internal WallowTenantInfo? Verified { get; private set; }

    public Task<string?> GetIdentifierAsync(object context)
    {
        if (_request is not null)
        {
            throw new InvalidOperationException("Tenant selection has already run for this request.");
        }

        _request = (HttpContext)context;
        string? claim = _request.User.Identity?.IsAuthenticated == true ? _request.User.GetTenantId() : null;
        return Task.FromResult(Guid.TryParse(claim, out Guid id) && id != Guid.Empty ? id.ToString("D") : null);
    }

    public async Task<WallowTenantInfo?> GetByIdentifierAsync(string identifier, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_request is null || Verified is not null || !Guid.TryParseExact(identifier, "D", out Guid id)
            || id == Guid.Empty || !Guid.TryParse(_request.User.GetTenantId(), out Guid requested) || id != requested)
        {
            return null;
        }

        ITenantDirectory? directory = _request.RequestServices.GetService<ITenantDirectory>();
        if (directory is null)
        {
            return null;
        }

        TenantAuthority? result = await directory.VerifyRequestAsync(_request, _request.RequestAborted);
        if (result is null || result.TenantId.Value != id || result.ProductId == Guid.Empty)
        {
            return null;
        }

        Verified = new WallowTenantInfo(result.TenantId, identifier, result.Name, RegionConfiguration.PrimaryRegion,
            result.ProductId, result.UserId, Subject: result.Subject);
        return Verified;
    }

    public Task<WallowTenantInfo?> GetAsync(TenantId id, CancellationToken cancellationToken = default) =>
        Task.FromResult(Verified?.Id == id ? Verified : null);

    public Task<bool> AddAsync(WallowTenantInfo tenantInfo, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<bool> UpdateAsync(WallowTenantInfo tenantInfo, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<bool> RemoveAsync(TenantId id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<bool> RemoveByIdentifierAsync(string identifier, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<IEnumerable<WallowTenantInfo>> GetAllAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<IEnumerable<WallowTenantInfo>> GetAllAsync(int take, int skip, CancellationToken cancellationToken = default) => throw new NotSupportedException();
}
