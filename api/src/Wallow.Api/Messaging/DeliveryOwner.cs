using Wallow.Shared.Infrastructure.Core.Messaging;
using Wolverine;

namespace Wallow.Api.Messaging;

/// <summary>Compares every supplied owner. No format or payload has precedence over another.</summary>
internal readonly record struct DeliveryOwner(Guid? TenantId, Guid? ProductId)
{
    public static DeliveryOwner Read(Envelope envelope, Guid? bodyTenant = null, Guid? bodyProduct = null)
    {
        Guid? native = envelope.TenantId is null ? null : Parse(envelope.TenantId);
        Guid? legacy = ReadHeader(envelope, TenantDelivery.TenantHeader);
        Guid? product = ReadHeader(envelope, TenantDelivery.ProductHeader);

        Guid? tenant = Agree(Agree(native, legacy), bodyTenant);
        product = Agree(product, bodyProduct);
        if (tenant is null && product is not null)
        {
            throw new UnauthorizedAccessException("Missing parent tenant.");
        }

        return new(tenant, product);
    }

    public static Guid? Agree(Guid? left, Guid? right)
    {
        if (left == Guid.Empty || right == Guid.Empty || (left.HasValue && right.HasValue && left != right))
        {
            throw new UnauthorizedAccessException("Inconsistent delivery owner.");
        }

        return left ?? right;
    }

    private static Guid? ReadHeader(Envelope envelope, string key)
    {
        foreach (string name in envelope.Headers.Keys)
        {
            if (name != key && name.Equals(key, StringComparison.OrdinalIgnoreCase))
            {
                throw new UnauthorizedAccessException("Ambiguous delivery header.");
            }
        }

        return envelope.Headers.TryGetValue(key, out string? value) ? Parse(value) : null;
    }

    private static Guid Parse(string? value) =>
        value is { Length: 36 } && Guid.TryParseExact(value, "D", out Guid parsed) && parsed != Guid.Empty
            ? parsed
            : throw new UnauthorizedAccessException("Invalid delivery address.");
}
