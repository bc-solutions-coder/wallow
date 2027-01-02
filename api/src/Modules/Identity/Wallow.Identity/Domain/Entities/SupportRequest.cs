using Wallow.Identity.Domain.Errors;
using Wallow.Shared.Kernel.Domain;
using Wallow.Shared.Kernel.Identity;

namespace Wallow.Identity.Domain.Entities;

/// <summary>Records a support decision. An approval does not add a membership or issue a data credential.</summary>
public sealed class SupportRequest
{
    public Guid Id { get; private set; }
    public TenantId TenantId { get; private set; }
    public ProductId ProductId { get; private set; }
    public Guid RequestedBy { get; private set; }
    public string Reason { get; private set; } = string.Empty;
    public DateTimeOffset RequestedAt { get; private set; }
    public DateTimeOffset ExpiresAt { get; private set; }
    public Guid? ApprovedBy { get; private set; }
    public DateTimeOffset? ApprovedAt { get; private set; }

    private SupportRequest() { }

    public static SupportRequest Request(Product product, Guid actorId, string reason, DateTimeOffset expiresAt, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(product);
        ArgumentNullException.ThrowIfNull(time);
        DateTimeOffset now = time.GetUtcNow();
        if (!product.IsActive || actorId == Guid.Empty || string.IsNullOrWhiteSpace(reason) || reason.Length > 1000 || expiresAt <= now)
        {
            throw new BusinessRuleException(IdentityErrors.InvalidSupportRequest);
        }

        return new SupportRequest
        {
            Id = Guid.NewGuid(),
            TenantId = product.TenantId,
            ProductId = product.Id,
            RequestedBy = actorId,
            RequestedAt = now,
            ExpiresAt = expiresAt.ToUniversalTime(),
            Reason = reason.Trim()
        };
    }

    public void Approve(Guid actor, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(time);
        DateTimeOffset now = time.GetUtcNow();
        if (actor == Guid.Empty || actor == RequestedBy || ApprovedBy is not null || ExpiresAt <= now)
        {
            throw new BusinessRuleException(IdentityErrors.InvalidSupportRequest);
        }

        ApprovedBy = actor;
        ApprovedAt = now;
    }
}
