using Wallow.Shared.Kernel.Identity;

namespace Wallow.Identity.Domain.Entities;

/// <summary>Persistent installation marker. A membership or operator change cannot reopen anonymous setup.</summary>
public sealed class Installation
{
    public int Id { get; private set; } = 1;
    public TenantId DefaultTenantId { get; private set; }
    public string SeedName { get; private set; } = string.Empty;
    public DateTimeOffset InstalledAt { get; private set; }

    private Installation() { }

    public static Installation Complete(Tenant tenant, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        ArgumentNullException.ThrowIfNull(time);
        return new Installation
        {
            DefaultTenantId = tenant.Id,
            SeedName = tenant.Name.Trim().ToUpperInvariant(),
            InstalledAt = time.GetUtcNow()
        };
    }
}
