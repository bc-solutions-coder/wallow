using Finbuckle.MultiTenant.EntityFrameworkCore.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Wallow.Inquiries.Infrastructure.Persistence;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;
using Wallow.Storage.Domain.Entities;
using Wallow.Storage.Infrastructure.Persistence;

namespace Wallow.Architecture.Tests.MultiTenancy;

[Trait("Category", "CrossTenant")]
public sealed class TenantOwnershipModelTests
{
    [Theory]
    [InlineData("Storage")]
    [InlineData("Inquiries")]
    public void Every_entity_has_an_explicit_owner(string module)
    {
        using DbContext db = CreateContext(module);
        ReferenceEquals(db.GetType().Assembly, ModuleLayout.Load(module, "Infrastructure")).Should().BeTrue();
        foreach (IEntityType entity in db.Model.GetEntityTypes())
        {
            if (entity.FindOwnership() is { } ownership)
            {
                // RetentionPolicy is table-split into the owning bucket.
                ownership.PrincipalEntityType.ClrType.Should().Be(typeof(StorageBucket));
                entity.GetTableName().Should().Be(ownership.PrincipalEntityType.GetTableName());
                continue;
            }

            VerifyTenant(entity);
        }
    }

    [Fact]
    public void Unclassified_entities_fail_the_inventory()
    {
        using UnclassifiedContext db = new();
        Action check = () => VerifyTenant(db.Model.GetEntityTypes().Single());
        check.Should().Throw<InvalidOperationException>().WithMessage("*UnclassifiedRow*");
    }

    [Fact]
    public void Sql_uses_the_single_owner_column_and_rejects_an_unbound_request()
    {
        using InquiriesDbContext db = new InquiriesDbContextFactory().CreateDbContext([]);
        db.Inquiries.ToQueryString().Should().Contain("='False'").And.Contain("tenant_id =");
        TenantId tenant = TenantId.New();
        db.SetTenant(tenant);
        string query = db.Inquiries.ToQueryString();
        query.Should().Contain("WHERE").And.Contain("tenant_id =").And.Contain(tenant.Value.ToString("D"));
        db.Database.GenerateCreateScript().Should().Contain("FOREIGN KEY (tenant_id, inquiry_id)")
            .And.Contain("REFERENCES inquiries.inquiries (tenant_id, id) ON DELETE CASCADE");
        using StorageDbContext storage = new StorageDbContextFactory().CreateDbContext([]);
        storage.Database.GenerateCreateScript().Should().Contain("FOREIGN KEY (tenant_id, bucket_id)")
            .And.Contain("REFERENCES storage.buckets (tenant_id, id) ON DELETE RESTRICT");
    }

    private static void VerifyTenant(IEntityType entity)
    {
        if (!typeof(ITenantScoped).IsAssignableFrom(entity.ClrType))
        {
            throw new InvalidOperationException($"Unclassified entity {entity.Name}");
        }

        entity.IsMultiTenant.Should().BeTrue();
        entity.FindDeclaredQueryFilter(Finbuckle.MultiTenant.Abstractions.Constants.TenantToken)
            .Should().NotBeNull();
        IProperty owner = entity.GetProperties().Single(p => p.GetColumnName() == "tenant_id");
        owner.Name.Should().Be(nameof(ITenantScoped.TenantId));
        owner.ClrType.Should().Be(typeof(TenantId));
        owner.IsShadowProperty().Should().BeFalse();
        owner.GetColumnType().Should().Be("uuid");
        owner.IsConcurrencyToken.Should().BeTrue();

        foreach (IIndex index in entity.GetIndexes().Where(i => i.IsUnique))
        {
            if (entity.ClrType == typeof(StoredFile) && index.Properties is [{ Name: nameof(StoredFile.StorageKey) }])
            {
                // Physical object keys must remain globally unique in the object store.
                continue;
            }

            index.Properties[0].Should().BeSameAs(owner);
        }

        foreach (IForeignKey key in entity.GetForeignKeys())
        {
            key.Properties[0].Should().BeSameAs(owner);
            key.PrincipalKey.Properties.Select(p => p.Name).Should().Equal("TenantId", "Id");
        }
    }

    private static DbContext CreateContext(string module) => module switch
    {
        "Inquiries" => new InquiriesDbContextFactory().CreateDbContext([]),
        "Storage" => new StorageDbContextFactory().CreateDbContext([]),
        _ => throw new ArgumentOutOfRangeException(nameof(module))
    };

    private sealed class UnclassifiedContext : DbContext
    {
        protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder) =>
            optionsBuilder.UseSqlite("Data Source=:memory:");

        protected override void OnModelCreating(ModelBuilder modelBuilder) =>
            modelBuilder.Entity<UnclassifiedRow>().HasKey(x => x.Id);
    }

    private sealed class UnclassifiedRow
    {
        public Guid Id { get; init; }
    }
}
