namespace Wallow.Shared.Kernel.Identity;

public readonly record struct ProductId(Guid Value) : IStronglyTypedId<ProductId>
{
    public static ProductId Create(Guid value) => new(value);
    public static ProductId New() => new(Guid.NewGuid());
}
