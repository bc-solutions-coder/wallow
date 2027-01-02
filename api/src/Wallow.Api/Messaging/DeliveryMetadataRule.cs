using Wallow.Shared.Infrastructure.Core.Messaging;
using Wolverine;

namespace Wallow.Api.Messaging;

/// <summary>
/// Wolverine runs this rule before enlisting outgoing envelopes. Nested sends inherit
/// the verified address, even when the retained parent only had the transition header.
/// </summary>
internal sealed class DeliveryMetadataRule : IEnvelopeRule
{
    public void Modify(Envelope envelope) => Stamp(null, envelope);

    public void ApplyCorrelation(IMessageContext originator, Envelope outgoing) =>
        Stamp(originator.Envelope, outgoing);

    internal static void Stamp(Envelope? parent, Envelope outgoing)
    {
        if (outgoing.Message is not { } message)
        {
            return;
        }

        DeliveryContract contract = DeliveryContract.For(message);
        if (contract.Kind is DeliveryKind.Other or DeliveryKind.Setup or DeliveryKind.Inline)
        {
            return;
        }

        DeliveryOwner target = DeliveryOwner.Read(outgoing, contract.TenantId);
        if (contract.Kind == DeliveryKind.Management)
        {
            if (target.TenantId is not null)
            {
                throw new UnauthorizedAccessException("Account messages cannot carry a business owner.");
            }

            return;
        }

        DeliveryOwner origin = parent is null
            ? default
            : DeliveryOwner.Read(parent, parent.Message is null ? null : DeliveryContract.For(parent.Message).TenantId);
        Guid tenant = DeliveryOwner.Agree(origin.TenantId, target.TenantId)
            ?? throw new UnauthorizedAccessException("Missing outgoing tenant.");
        Guid? product = DeliveryOwner.Agree(origin.ProductId, target.ProductId);
        if (contract.State is not null && product is not null)
        {
            throw new UnauthorizedAccessException("Tenant lifecycle messages cannot select a product.");
        }

        Address(outgoing, tenant, product);
    }

    internal static void Address(Envelope envelope, Guid tenantId, Guid? productId)
    {
        envelope.TenantId = tenantId.ToString("D");
        envelope.Headers[TenantDelivery.TenantHeader] = envelope.TenantId;
        if (productId is Guid product)
        {
            envelope.Headers[TenantDelivery.ProductHeader] = product.ToString("D");
        }
    }
}
