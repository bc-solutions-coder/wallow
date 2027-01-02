using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Wallow.Identity.Application.Commands.BootstrapAdmin;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Infrastructure.Persistence;

namespace Wallow.Identity.Infrastructure.Services;

/// <summary>Shared first-run transaction for the anonymous setup endpoint and standalone seeder.</summary>
public sealed class BootstrapAdminService(
    UserManager<WallowUser> userManager,
    IdentityDbContext db,
    TimeProvider time) : IBootstrapAdminService
{
    public Task<bool> TryInstallAsync(BootstrapAdminCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (db.Database.CurrentTransaction is not null)
        {
            return InstallAsync(command, ct);
        }

        return db.Database.CreateExecutionStrategy().ExecuteAsync(async token =>
        {
            await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(token);
            try
            {
                bool installed = await InstallAsync(command, token);
                if (installed)
                {
                    await transaction.CommitAsync(token);
                }

                return installed;
            }
            catch
            {
                db.ChangeTracker.Clear();
                throw;
            }
        }, ct);
    }

    private async Task<bool> InstallAsync(BootstrapAdminCommand command, CancellationToken ct)
    {
        // Both entry points must observe the installation marker after obtaining the lock.
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(441, 412)", ct);
        if (await db.Installations.AnyAsync(ct) || await userManager.FindByEmailAsync(command.Email) is not null)
        {
            return false;
        }

        string name = command.OrganizationName.Trim();
        string slug = name.ToLowerInvariant().Replace(' ', '-');
        Tenant? tenant = await db.Tenants.SingleOrDefaultAsync(t => t.Slug == slug, ct);
        if (tenant is not null && (!tenant.IsActive || tenant.IsPlatformSuspended ||
            !string.Equals(tenant.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        WallowUser user = WallowUser.Create(command.FirstName, command.LastName, command.Email, time);
        user.EmailConfirmed = true;
        IdentityResult result = await userManager.CreateAsync(user, command.Password);
        if (!result.Succeeded)
        {
            return false;
        }

        if (tenant is null)
        {
            tenant = Tenant.Create(name, slug, user.Id, time);
            db.Tenants.Add(tenant);
            db.Products.Add(Product.CreateDefault(tenant.Id));
        }

        db.PlatformOperators.Add(PlatformOperator.Appoint(user, time));
        db.Installations.Add(Installation.Complete(tenant, time));
        await db.SaveChangesAsync(ct);
        return true;
    }
}
