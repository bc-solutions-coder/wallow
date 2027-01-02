using Finbuckle.MultiTenant.EntityFrameworkCore.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Shared.Infrastructure.Core.Persistence;

public static class TenantOwnershipModel
{
    /// <summary>
    /// Run after module mappings so that the Finbuckle filter uses the existing UUID conversion.
    /// The concurrency token puts the owner in detached UPDATE and DELETE predicates too.
    /// </summary>
    public static void ApplyTenantOwnership(this ModelBuilder modelBuilder)
    {
        foreach (IMutableEntityType type in modelBuilder.Model.GetEntityTypes().ToArray())
        {
            if (!typeof(ITenantScoped).IsAssignableFrom(type.ClrType))
            {
                continue;
            }

            IMutableProperty? owner = type.FindProperty(nameof(ITenantScoped.TenantId));
            if (owner is null || owner.IsShadowProperty() || owner.ClrType != typeof(TenantId))
            {
                throw new InvalidOperationException($"{type.Name} must map its typed TenantId before applying isolation.");
            }

            EntityTypeBuilder builder = modelBuilder.Entity(type.ClrType);
            builder.IsMultiTenant<TenantId>();
            builder.Property<TenantId>(owner.Name).IsConcurrencyToken();
        }
    }
}
