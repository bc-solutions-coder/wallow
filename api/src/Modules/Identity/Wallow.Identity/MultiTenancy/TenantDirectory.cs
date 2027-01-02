using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Infrastructure.Persistence;
using Wallow.Identity.Domain.Enums;
using Wallow.Shared.Kernel.Extensions;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Identity.Infrastructure.MultiTenancy;

public sealed class TenantDirectory(IDbContextFactory<IdentityDbContext> factory) : ITenantDirectory
{
    public async Task<TenantAuthority?> VerifyRequestAsync(HttpContext context, CancellationToken cancellationToken)
    {
        if (context.User.Identity?.IsAuthenticated != true
            || !Guid.TryParse(context.User.GetTenantId(), out Guid tenantId)
            || tenantId == Guid.Empty || context.User.FindAll("org_id").Count() != 1
            || context.User.FindAll("product_id").Skip(1).Any())
        {
            return null;
        }

        Guid? userId = Guid.TryParse(context.User.GetUserId(), out Guid id) && id != Guid.Empty ? id : null;
        string? product = context.User.FindFirst("product_id")?.Value;
        if (context.User.Identity.AuthenticationType == "ApiKey")
        {
            // Key usage was recorded conditionally against the live owner in the authentication scope.
            return product is null && userId.HasValue && context.Items.ContainsKey(typeof(ApiKeyValidationResult))
                ? new TenantAuthority(new TenantId(tenantId), string.Empty, null, userId, $"user:{userId.Value:D}")
                : null;
        }

        if (!Guid.TryParse(product, out Guid productId) || productId == Guid.Empty)
        {
            return null;
        }

        IProductCredentialVerifier? verifier = context.RequestServices.GetService<IProductCredentialVerifier>();
        if (verifier is null)
        {
            return null;
        }

        VerifiedProductCredential? credential = await verifier.VerifyAsync(context.User, cancellationToken);
        if (credential is null || credential.TenantId != tenantId || credential.ProductId != productId)
        {
            return null;
        }

        string? actorType = context.User.FindFirst("actor_type")?.Value;
        if (actorType is not ("user" or "machine")
            || !Guid.TryParse(context.User.FindFirst("sub")?.Value, out Guid subject) || subject == Guid.Empty)
        {
            return null;
        }

        context.Items[typeof(VerifiedProductCredential)] = credential;
        return new TenantAuthority(new TenantId(tenantId), credential.TenantName, productId,
            actorType == "user" ? subject : null, $"{actorType}:{subject:D}");
    }

    public async Task<string?> VerifyWorkerAsync(
        TenantId tenantId, Guid? productId, TenantLifecycle? lifecycle, CancellationToken cancellationToken, Guid? recipientId = null)
    {
        if (tenantId == default || productId == Guid.Empty || (lifecycle.HasValue && productId.HasValue)
            || (recipientId.HasValue && (!productId.HasValue || recipientId == Guid.Empty)))
        {
            return null;
        }

        await using IdentityDbContext directory = await factory.CreateDbContextAsync(cancellationToken);
        IQueryable<Tenant> tenant = directory.Tenants.AsNoTracking().Where(t => t.Id == tenantId);
        tenant = lifecycle switch
        {
            null => tenant.Where(t => t.IsActive && t.ArchivedAt == null && t.PlatformSuspendedAt == null),
            TenantLifecycle.Archived => tenant.Where(t => !t.IsActive && t.ArchivedAt != null),
            TenantLifecycle.Suspended => tenant.Where(t => t.PlatformSuspendedAt != null),
            _ => tenant.Where(t => false)
        };
        if (productId is { } value)
        {
            ProductId required = ProductId.Create(value);
            tenant = tenant.Where(t => directory.Products.Any(p => p.Id == required && p.TenantId == t.Id && p.IsActive));
            if (recipientId is { } recipient)
            {
                tenant = tenant.Where(t => directory.Users.Any(u => u.Id == recipient && u.IsActive)
                    && directory.Memberships.Any(m => m.TenantId == t.Id && m.UserId == recipient && m.Status == MembershipStatus.Active)
                    && directory.ProductAdmissions.Any(a => a.TenantId == t.Id && a.ProductId == required
                        && a.UserId == recipient && (a.Role == "customer" || a.Role == "inquiries_reviewer")));
            }
        }

        return await tenant.Select(t => t.Name).SingleOrDefaultAsync(cancellationToken);
    }
}
