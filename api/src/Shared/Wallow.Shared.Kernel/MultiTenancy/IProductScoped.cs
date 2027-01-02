namespace Wallow.Shared.Kernel.MultiTenancy;

public interface IProductScoped : ITenantScoped
{
    Guid ProductId { get; }
}
