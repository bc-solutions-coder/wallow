namespace Wallow.Shared.Kernel.MultiTenancy;

public interface ITenantOrProductScoped : ITenantScoped
{
    Guid? ProductId { get; }
}
