using System.Security.Claims;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using OpenIddict.Abstractions;
using Wallow.Identity.Api.Controllers;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Domain.Identity;
using Wallow.Identity.Infrastructure.Persistence;
using Wallow.Identity.Infrastructure.Repositories;
using Wallow.Identity.Infrastructure.Services;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;
using Wolverine;
using Wolverine.EntityFrameworkCore;

namespace Wallow.Identity.Tests.Api.Controllers;

internal sealed class OrganizationActions : IDisposable
{
    public Guid Id { get; } = Guid.NewGuid();
    public Guid Actor { get; } = Guid.NewGuid();
    public FakeTimeProvider Clock { get; } = new(DateTimeOffset.UtcNow);
    public IMessageBus Bus { get; } = Substitute.For<IMessageBus>();
    public IdentityDbContext Db { get; }
    public OrganizationsController Controller { get; }

    public OrganizationActions()
    {
        TenantContext tenant = new();
        tenant.SetTenant(TenantId.Create(Id));
        DbContextOptions<IdentityDbContext> options = new DbContextOptionsBuilder<IdentityDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        Db = new IdentityDbContext(options, new EphemeralDataProtectionProvider());
        Db.SetTenant(tenant.TenantId);

        OrganizationService service = new(
            Substitute.For<IIdentityMailIssuer>(),
            Substitute.For<IOrganizationRepository>(), new MembershipRepository(Db), Db,
            Substitute.For<IAccessRevoker>(), Substitute.For<IOrganizationAdminEmailResolver>(),
            Substitute.For<ILastOwnerGuard>(), Substitute.For<IRegisteredClientRepository>(),
            Substitute.For<IOpenIddictApplicationManager>(), Bus, Substitute.For<IDbContextOutbox>(),
            Clock, NullLogger<OrganizationService>.Instance);

        Controller = new OrganizationsController(service, Substitute.For<IMembershipReviewService>(),
            tenant, Substitute.For<IOrganizationAccessPolicy>())
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", Actor.ToString())], "test")),
                },
            },
        };
    }

    public async Task SeedBrandingAsync(CancellationToken ct)
    {
        Db.OrganizationBrandings.Add(OrganizationBranding.Create(OrganizationId.Create(Id),
            TenantId.Create(Id), "/old.svg", "#111111", "#222222", Guid.NewGuid(), Clock));
        await Db.SaveChangesAsync(ct);
        Db.ChangeTracker.Clear();
    }

    public async Task SeedSettingsAsync(CancellationToken ct)
    {
        Db.OrganizationSettings.Add(OrganizationSettings.Create(OrganizationId.Create(Id),
            TenantId.Create(Id), true, true, 14, Guid.NewGuid(), Clock));
        await Db.SaveChangesAsync(ct);
        Db.ChangeTracker.Clear();
    }

    public void Dispose() => Db.Dispose();
}
