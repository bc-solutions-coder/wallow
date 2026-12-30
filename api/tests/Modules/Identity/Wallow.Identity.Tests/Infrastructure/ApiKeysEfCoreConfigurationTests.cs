using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Infrastructure.Persistence;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Identity.Tests.Infrastructure;

public sealed class ApiKeysEfCoreConfigurationTests : IDisposable
{
    private readonly IdentityDbContext _context;
    private readonly IModel _model;

    public ApiKeysEfCoreConfigurationTests()
    {
        TenantContext tenantContext = new TenantContext();
        tenantContext.SetTenant(TenantId.New(), "TestTenant");

        DbContextOptions<IdentityDbContext> options = new DbContextOptionsBuilder<IdentityDbContext>()
            .UseNpgsql("Host=localhost;Database=unused")
            .Options;

        _context = new IdentityDbContext(options, new EphemeralDataProtectionProvider());
        _context.SetTenant(tenantContext.TenantId);
        _model = _context.Model;
    }

    public void Dispose()
    {
        _context.Dispose();
    }

    [Fact]
    public void ApiKey_MapsToCorrectTable()
    {
        IEntityType? entityType = _model.FindEntityType(typeof(ApiKey));

        entityType.Should().NotBeNull();
        entityType!.GetTableName().Should().Be("api_keys");
        entityType.GetSchema().Should().Be("identity");
    }

    [Fact]
    public void ApiKey_HasCorrectColumnNames()
    {
        IEntityType? entityType = _model.FindEntityType(typeof(ApiKey));
        entityType.Should().NotBeNull();

        entityType!.FindProperty("Id")!.GetColumnName().Should().Be("id");
        entityType.FindProperty("TenantId")!.GetColumnName().Should().Be("tenant_id");
        entityType.FindProperty("OwnerId")!.GetColumnName().Should().Be("owner_id");
        entityType.FindProperty("HashedKey")!.GetColumnName().Should().Be("hashed_key");
        entityType.FindProperty("DisplayName")!.GetColumnName().Should().Be("display_name");
        entityType.FindProperty("_scopes")!.GetColumnName().Should().Be("scopes");
        entityType.FindProperty("ExpiresAt")!.GetColumnName().Should().Be("expires_at");
        entityType.FindProperty("IsRevoked")!.GetColumnName().Should().Be("is_revoked");
        entityType.FindProperty("CreatedAt")!.GetColumnName().Should().Be("created_at");
        entityType.FindProperty("UpdatedAt")!.GetColumnName().Should().Be("updated_at");
        entityType.FindProperty("CreatedBy")!.GetColumnName().Should().Be("created_by");
        entityType.FindProperty("UpdatedBy")!.GetColumnName().Should().Be("updated_by");
    }

    [Fact]
    public void ApiKey_Id_HasValueConverter()
    {
        IEntityType? entityType = _model.FindEntityType(typeof(ApiKey));
        IProperty? idProperty = entityType!.FindProperty("Id");

        idProperty!.GetValueConverter().Should().NotBeNull();
    }

    [Fact]
    public void ApiKey_TenantId_HasValueConverter()
    {
        IEntityType? entityType = _model.FindEntityType(typeof(ApiKey));
        IProperty? tenantIdProperty = entityType!.FindProperty("TenantId");

        tenantIdProperty!.GetValueConverter().Should().NotBeNull();
    }

    [Fact]
    public void ApiKey_OwnerId_IsRequiredUuid()
    {
        IEntityType? entityType = _model.FindEntityType(typeof(ApiKey));
        IProperty? property = entityType!.FindProperty("OwnerId");

        property!.ClrType.Should().Be<Guid>();
        property.GetColumnType().Should().Be("uuid");
        property.IsNullable.Should().BeFalse();
    }

    [Fact]
    public void ApiKey_HashedKey_HasMaxLength128_And_IsRequired()
    {
        IEntityType? entityType = _model.FindEntityType(typeof(ApiKey));
        IProperty? property = entityType!.FindProperty("HashedKey");

        property!.GetMaxLength().Should().Be(128);
        property.IsNullable.Should().BeFalse();
    }

    [Fact]
    public void ApiKey_DisplayName_HasMaxLength100_And_IsRequired()
    {
        IEntityType? entityType = _model.FindEntityType(typeof(ApiKey));
        IProperty? property = entityType!.FindProperty("DisplayName");

        property!.GetMaxLength().Should().Be(100);
        property.IsNullable.Should().BeFalse();
    }

    [Fact]
    public void ApiKey_Scopes_HasColumnTypeJsonb()
    {
        IEntityType? entityType = _model.FindEntityType(typeof(ApiKey));
        IProperty? property = entityType!.FindProperty("_scopes");

        property!.GetColumnType().Should().Be("jsonb");
    }

    [Fact]
    public void ApiKey_HasIndexOnTenantId()
    {
        IEntityType? entityType = _model.FindEntityType(typeof(ApiKey));

        IEnumerable<IIndex> indexes = entityType!.GetIndexes();
        indexes.Should().Contain(i => i.Properties.Any(p => p.Name == "TenantId"));
    }

    [Fact]
    public void ApiKey_HasIndexOnOwnerId()
    {
        IEntityType? entityType = _model.FindEntityType(typeof(ApiKey));

        IEnumerable<IIndex> indexes = entityType!.GetIndexes();
        indexes.Should().Contain(i => i.Properties.Any(p => p.Name == "OwnerId"));
    }

    [Fact]
    public void IdentityDbContext_SetsQueryTrackingBehaviorToNoTracking()
    {
        _context.ChangeTracker.QueryTrackingBehavior.Should().Be(QueryTrackingBehavior.NoTracking);
    }

    [Fact]
    public void IdentityDbContext_AppliesTenantQueryFilter_ToApiKey()
    {
        IEntityType? entityType = _model.FindEntityType(typeof(ApiKey));

        entityType!.GetDeclaredQueryFilters().Should().NotBeEmpty();
    }
}
