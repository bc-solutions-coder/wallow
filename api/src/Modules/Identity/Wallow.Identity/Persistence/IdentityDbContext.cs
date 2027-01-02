using System.Linq.Expressions;
using System.Reflection;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using OpenIddict.EntityFrameworkCore.Models;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Infrastructure.Modules;
using Wallow.Shared.Infrastructure.Settings;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;
using AspNetIdentityDbContext = Microsoft.AspNetCore.Identity.EntityFrameworkCore.IdentityDbContext<
    Wallow.Identity.Domain.Entities.WallowUser,
    Wallow.Identity.Domain.Entities.WallowRole,
    System.Guid>;

namespace Wallow.Identity.Infrastructure.Persistence;

public sealed class IdentityDbContext : AspNetIdentityDbContext, ITenantAwareContext
{
    // Retained on the DI contract for forks that encrypt persisted columns; currently unread.
#pragma warning disable IDE0052
    private readonly IDataProtectionProvider _dataProtectionProvider;
#pragma warning restore IDE0052

    // ReSharper disable once InconsistentNaming — Field must be accessible for expression tree access in query filters
#pragma warning disable SA1401, CA1051, IDE1006, IDE0052
    private TenantId _tenantId;
#pragma warning restore SA1401, CA1051, IDE1006, IDE0052

    public DbSet<ApiKey> ApiKeys => Set<ApiKey>();
    public DbSet<ApiScope> ApiScopes => Set<ApiScope>();
    public DbSet<TenantSettingEntity> TenantSettings => Set<TenantSettingEntity>();
    public DbSet<UserSettingEntity> UserSettings => Set<UserSettingEntity>();
    public DbSet<Installation> Installations => Set<Installation>();
    public DbSet<PlatformOperator> PlatformOperators => Set<PlatformOperator>();
    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<ProductAdmission> ProductAdmissions => Set<ProductAdmission>();
    public DbSet<Membership> Memberships => Set<Membership>();
    public DbSet<Invitation> Invitations => Set<Invitation>();
    public DbSet<OrganizationSettings> OrganizationSettings => Set<OrganizationSettings>();
    public DbSet<OrganizationBranding> OrganizationBrandings => Set<OrganizationBranding>();
    public DbSet<ActiveSession> ActiveSessions => Set<ActiveSession>();
    public DbSet<SsoSessionClient> SsoSessionClients => Set<SsoSessionClient>();
    public DbSet<TelemetryRegistration> TelemetryRegistrations => Set<TelemetryRegistration>();
    public DbSet<RegisteredClient> RegisteredClients => Set<RegisteredClient>();

    public TenantId CurrentTenantId => _tenantId;

    public IdentityDbContext(
        DbContextOptions<IdentityDbContext> options,
        IDataProtectionProvider dataProtectionProvider) : base(options)
    {
        _tenantId = default;
        _dataProtectionProvider = dataProtectionProvider;
        ChangeTracker.QueryTrackingBehavior = QueryTrackingBehavior.NoTracking;
    }

    public void SetTenant(TenantId tenantId)
    {
        _tenantId = tenantId;
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.HasDefaultSchema(IdentityModule.Schema);

        builder.UseOpenIddict<Guid>();

        ConfigureIdentityTables(builder);

        builder.ApplyConfigurationsFromAssembly(typeof(IdentityDbContext).Assembly);
        builder.ApplySettingsConfigurations();

        // Indexes for efficient token cleanup (pruning expired/revoked tokens)
        builder.Entity<OpenIddictEntityFrameworkCoreToken<Guid>>(b =>
        {
            b.HasIndex(t => t.ExpirationDate);
            b.HasIndex("Status", "ExpirationDate");
        });

        ApplyTenantQueryFilters(builder);
    }

    private static void ConfigureIdentityTables(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<WallowUser>(b =>
        {
            b.ToTable("users");
            b.Property(u => u.FirstName).HasColumnName("first_name").HasMaxLength(256);
            b.Property(u => u.LastName).HasColumnName("last_name").HasMaxLength(256);
            b.Property(u => u.IsActive).HasColumnName("is_active");
            b.Property(u => u.CreatedAt).HasColumnName("created_at");
            b.Property(u => u.DeactivatedAt).HasColumnName("deactivated_at");
            b.Property(u => u.MfaEnabled).HasColumnName("mfa_enabled");
            b.Property(u => u.MfaMethod).HasColumnName("mfa_method").HasMaxLength(50);
            b.Property(u => u.TotpSecretEncrypted).HasColumnName("totp_secret_encrypted").HasMaxLength(512);
            b.Property(u => u.BackupCodesHash).HasColumnName("backup_codes_hash").HasMaxLength(1024);
            b.Property(u => u.Id).HasColumnName("id");
            b.Property(u => u.UserName).HasColumnName("user_name");
            b.Property(u => u.NormalizedUserName).HasColumnName("normalized_user_name");
            b.Property(u => u.Email).HasColumnName("email");
            b.Property(u => u.NormalizedEmail).HasColumnName("normalized_email");
            b.Property(u => u.EmailConfirmed).HasColumnName("email_confirmed");
            b.Property(u => u.PasswordHash).HasColumnName("password_hash");
            b.Property(u => u.SecurityStamp).HasColumnName("security_stamp");
            b.Property(u => u.ConcurrencyStamp).HasColumnName("concurrency_stamp");
            b.Property(u => u.PhoneNumber).HasColumnName("phone_number");
            b.Property(u => u.PhoneNumberConfirmed).HasColumnName("phone_number_confirmed");
            b.Property(u => u.TwoFactorEnabled).HasColumnName("two_factor_enabled");
            b.Property(u => u.LockoutEnd).HasColumnName("lockout_end");
            b.Property(u => u.LockoutEnabled).HasColumnName("lockout_enabled");
            b.Property(u => u.AccessFailedCount).HasColumnName("access_failed_count");
        });

        modelBuilder.Entity<WallowRole>(b =>
        {
            b.ToTable("roles");
            b.Property(r => r.TenantId).HasColumnName("tenant_id");
            b.Property(r => r.Id).HasColumnName("id");
            b.Property(r => r.Name).HasColumnName("name");
            b.Property(r => r.NormalizedName).HasColumnName("normalized_name");
            b.Property(r => r.ConcurrencyStamp).HasColumnName("concurrency_stamp");

            b.HasIndex(r => new { r.TenantId, r.NormalizedName });
        });

        // Roles belong to organization memberships; the global user-role join is not mapped.
        modelBuilder.Ignore<IdentityUserRole<Guid>>();

        modelBuilder.Entity<IdentityUserClaim<Guid>>(b =>
        {
            b.ToTable("user_claims");
            b.Property(uc => uc.Id).HasColumnName("id");
            b.Property(uc => uc.UserId).HasColumnName("user_id");
            b.Property(uc => uc.ClaimType).HasColumnName("claim_type");
            b.Property(uc => uc.ClaimValue).HasColumnName("claim_value");
        });

        modelBuilder.Entity<IdentityUserLogin<Guid>>(b =>
        {
            b.ToTable("user_logins");
            b.Property(ul => ul.LoginProvider).HasColumnName("login_provider");
            b.Property(ul => ul.ProviderKey).HasColumnName("provider_key");
            b.Property(ul => ul.ProviderDisplayName).HasColumnName("provider_display_name");
            b.Property(ul => ul.UserId).HasColumnName("user_id");
        });

        modelBuilder.Entity<IdentityUserToken<Guid>>(b =>
        {
            b.ToTable("user_tokens");
            b.Property(ut => ut.UserId).HasColumnName("user_id");
            b.Property(ut => ut.LoginProvider).HasColumnName("login_provider");
            b.Property(ut => ut.Name).HasColumnName("name");
            b.Property(ut => ut.Value).HasColumnName("value");
        });

        modelBuilder.Entity<IdentityRoleClaim<Guid>>(b =>
        {
            b.ToTable("role_claims");
            b.Property(rc => rc.Id).HasColumnName("id");
            b.Property(rc => rc.RoleId).HasColumnName("role_id");
            b.Property(rc => rc.ClaimType).HasColumnName("claim_type");
            b.Property(rc => rc.ClaimValue).HasColumnName("claim_value");
        });
    }

    private void ApplyTenantQueryFilters(ModelBuilder modelBuilder)
    {
        foreach (IMutableEntityType entityType in modelBuilder.Model.GetEntityTypes())
        {
            if (typeof(ITenantScoped).IsAssignableFrom(entityType.ClrType))
            {
                ParameterExpression parameter = Expression.Parameter(entityType.ClrType, "e");
                MemberExpression property = Expression.Property(parameter, nameof(ITenantScoped.TenantId));

                ConstantExpression contextExpression = Expression.Constant(this);
                MemberExpression tenantIdField = Expression.Field(
                    contextExpression,
                    typeof(IdentityDbContext).GetField("_tenantId",
                        BindingFlags.NonPublic | BindingFlags.Instance)!);

                BinaryExpression equals = Expression.Equal(property, tenantIdField);
                LambdaExpression lambda = Expression.Lambda(equals, parameter);

                modelBuilder.Entity(entityType.ClrType).HasQueryFilter(lambda);
            }
        }
    }
}
