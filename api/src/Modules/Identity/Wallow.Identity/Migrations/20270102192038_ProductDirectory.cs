using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Wallow.Identity.Infrastructure.Migrations;

/// <inheritdoc />
public partial class _20270102192038_ProductDirectory : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // This is a fresh installation boundary. Never discard a populated directory.
        migrationBuilder.Sql("""
            DO $$
            BEGIN
                IF EXISTS (SELECT FROM identity.organizations)
                   OR EXISTS (SELECT FROM identity.memberships)
                   OR EXISTS (SELECT FROM identity.registered_clients) THEN
                    RAISE EXCEPTION 'Product directory requires a fresh Wallow database. Recreate the disposable installation before seeding.';
                END IF;
            END $$;
            """);

        migrationBuilder.DropForeignKey(
            name: "FK_organization_branding_organizations_organization_id",
            schema: "identity",
            table: "organization_branding");

        migrationBuilder.DropForeignKey(
            name: "FK_organization_settings_organizations_organization_id",
            schema: "identity",
            table: "organization_settings");

        migrationBuilder.DropTable(
            name: "organizations",
            schema: "identity");

        migrationBuilder.DropIndex(
            name: "IX_registered_clients_organization_id",
            schema: "identity",
            table: "registered_clients");

        migrationBuilder.DropIndex(
            name: "IX_organization_settings_organization_id",
            schema: "identity",
            table: "organization_settings");

        migrationBuilder.DropIndex(
            name: "IX_organization_settings_tenant_id",
            schema: "identity",
            table: "organization_settings");

        migrationBuilder.DropIndex(
            name: "IX_organization_branding_organization_id",
            schema: "identity",
            table: "organization_branding");

        migrationBuilder.DropIndex(
            name: "IX_organization_branding_tenant_id",
            schema: "identity",
            table: "organization_branding");

        migrationBuilder.DropIndex(
            name: "IX_memberships_user_id_organization_id",
            schema: "identity",
            table: "memberships");

        migrationBuilder.DropColumn(
            name: "organization_id",
            schema: "identity",
            table: "organization_settings");

        migrationBuilder.DropColumn(
            name: "organization_id",
            schema: "identity",
            table: "organization_branding");

        migrationBuilder.RenameColumn(
            name: "organization_id",
            schema: "identity",
            table: "registered_clients",
            newName: "tenant_id");

        migrationBuilder.RenameColumn(
            name: "organization_id",
            schema: "identity",
            table: "memberships",
            newName: "tenant_id");

        migrationBuilder.RenameIndex(
            name: "IX_memberships_organization_id",
            schema: "identity",
            table: "memberships",
            newName: "IX_memberships_tenant_id");

        migrationBuilder.AddColumn<Guid>(
            name: "product_id",
            schema: "identity",
            table: "registered_clients",
            type: "uuid",
            nullable: false);

        migrationBuilder.AddUniqueConstraint(
            name: "AK_memberships_tenant_id_user_id",
            schema: "identity",
            table: "memberships",
            columns: new[] { "tenant_id", "user_id" });

        migrationBuilder.CreateTable(
            name: "tenants",
            schema: "identity",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                name = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                slug = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                domain = table.Column<string>(type: "character varying(253)", maxLength: 253, nullable: true),
                is_active = table.Column<bool>(type: "boolean", nullable: false),
                archived_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                archived_by = table.Column<Guid>(type: "uuid", nullable: true),
                platform_suspended_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                platform_suspended_by = table.Column<Guid>(type: "uuid", nullable: true),
                platform_suspension_reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                created_by = table.Column<Guid>(type: "uuid", nullable: true),
                updated_by = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_tenants", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "products",
            schema: "identity",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                name = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                slug = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                is_active = table.Column<bool>(type: "boolean", nullable: false),
                is_default = table.Column<bool>(type: "boolean", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_products", x => x.id);
                table.UniqueConstraint("AK_products_tenant_id_id", x => new { x.tenant_id, x.id });
                table.CheckConstraint("ck_product_distinct_id", "tenant_id <> id");
                table.ForeignKey(
                    name: "FK_products_tenants_tenant_id",
                    column: x => x.tenant_id,
                    principalSchema: "identity",
                    principalTable: "tenants",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "product_admissions",
            schema: "identity",
            columns: table => new
            {
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                product_id = table.Column<Guid>(type: "uuid", nullable: false),
                user_id = table.Column<Guid>(type: "uuid", nullable: false),
                role = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                granted_by = table.Column<Guid>(type: "uuid", nullable: false),
                granted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_product_admissions", x => new { x.tenant_id, x.product_id, x.user_id, x.role });
                table.ForeignKey(
                    name: "FK_product_admissions_memberships_tenant_id_user_id",
                    columns: x => new { x.tenant_id, x.user_id },
                    principalSchema: "identity",
                    principalTable: "memberships",
                    principalColumns: new[] { "tenant_id", "user_id" },
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_product_admissions_products_tenant_id_product_id",
                    columns: x => new { x.tenant_id, x.product_id },
                    principalSchema: "identity",
                    principalTable: "products",
                    principalColumns: new[] { "tenant_id", "id" },
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_registered_clients_tenant_id_product_id",
            schema: "identity",
            table: "registered_clients",
            columns: new[] { "tenant_id", "product_id" });

        migrationBuilder.CreateIndex(
            name: "IX_organization_settings_tenant_id",
            schema: "identity",
            table: "organization_settings",
            column: "tenant_id",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_organization_branding_tenant_id",
            schema: "identity",
            table: "organization_branding",
            column: "tenant_id",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_memberships_user_id",
            schema: "identity",
            table: "memberships",
            column: "user_id");

        migrationBuilder.CreateIndex(
            name: "IX_product_admissions_tenant_id_user_id",
            schema: "identity",
            table: "product_admissions",
            columns: new[] { "tenant_id", "user_id" });

        migrationBuilder.CreateIndex(
            name: "IX_products_tenant_id",
            schema: "identity",
            table: "products",
            column: "tenant_id",
            unique: true,
            filter: "is_default");

        migrationBuilder.CreateIndex(
            name: "IX_products_tenant_id_slug",
            schema: "identity",
            table: "products",
            columns: new[] { "tenant_id", "slug" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_tenants_slug",
            schema: "identity",
            table: "tenants",
            column: "slug",
            unique: true);

        migrationBuilder.AddForeignKey(
            name: "FK_memberships_tenants_tenant_id",
            schema: "identity",
            table: "memberships",
            column: "tenant_id",
            principalSchema: "identity",
            principalTable: "tenants",
            principalColumn: "id",
            onDelete: ReferentialAction.Cascade);

        migrationBuilder.AddForeignKey(
            name: "FK_memberships_users_user_id",
            schema: "identity",
            table: "memberships",
            column: "user_id",
            principalSchema: "identity",
            principalTable: "users",
            principalColumn: "id",
            onDelete: ReferentialAction.Cascade);

        migrationBuilder.AddForeignKey(
            name: "FK_organization_branding_tenants_tenant_id",
            schema: "identity",
            table: "organization_branding",
            column: "tenant_id",
            principalSchema: "identity",
            principalTable: "tenants",
            principalColumn: "id",
            onDelete: ReferentialAction.Cascade);

        migrationBuilder.AddForeignKey(
            name: "FK_organization_settings_tenants_tenant_id",
            schema: "identity",
            table: "organization_settings",
            column: "tenant_id",
            principalSchema: "identity",
            principalTable: "tenants",
            principalColumn: "id",
            onDelete: ReferentialAction.Cascade);

        migrationBuilder.AddForeignKey(
            name: "FK_registered_clients_products_tenant_id_product_id",
            schema: "identity",
            table: "registered_clients",
            columns: new[] { "tenant_id", "product_id" },
            principalSchema: "identity",
            principalTable: "products",
            principalColumns: new[] { "tenant_id", "id" },
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.Sql("""
            CREATE FUNCTION identity.reject_owner_change() RETURNS trigger
                LANGUAGE plpgsql AS $$
            BEGIN
                RAISE EXCEPTION 'Immutable owner or identifier on %', TG_TABLE_NAME USING ERRCODE = '23514';
            END $$;

            CREATE TRIGGER tenant_identity BEFORE UPDATE ON identity.tenants
            FOR EACH ROW WHEN (OLD.id IS DISTINCT FROM NEW.id)
            EXECUTE FUNCTION identity.reject_owner_change();

            CREATE TRIGGER product_identity BEFORE UPDATE ON identity.products
            FOR EACH ROW WHEN ((OLD.tenant_id, OLD.id, OLD.is_default)
                IS DISTINCT FROM (NEW.tenant_id, NEW.id, NEW.is_default))
            EXECUTE FUNCTION identity.reject_owner_change();

            CREATE TRIGGER client_identity BEFORE UPDATE ON identity.registered_clients
            FOR EACH ROW WHEN ((OLD.tenant_id, OLD.product_id, OLD.id, OLD.client_id, OLD.kind)
                IS DISTINCT FROM (NEW.tenant_id, NEW.product_id, NEW.id, NEW.client_id, NEW.kind))
            EXECUTE FUNCTION identity.reject_owner_change();

            CREATE TRIGGER membership_identity BEFORE UPDATE ON identity.memberships
            FOR EACH ROW WHEN ((OLD.tenant_id, OLD.user_id, OLD.id)
                IS DISTINCT FROM (NEW.tenant_id, NEW.user_id, NEW.id))
            EXECUTE FUNCTION identity.reject_owner_change();

            CREATE TRIGGER admission_identity BEFORE UPDATE ON identity.product_admissions
            FOR EACH ROW WHEN ((OLD.tenant_id, OLD.product_id, OLD.user_id, OLD.role)
                IS DISTINCT FROM (NEW.tenant_id, NEW.product_id, NEW.user_id, NEW.role))
            EXECUTE FUNCTION identity.reject_owner_change();
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DO $$
            BEGIN
                IF EXISTS (SELECT FROM identity.tenants) THEN
                    RAISE EXCEPTION 'Cannot revert a populated product directory.';
                END IF;
            END $$;
            DROP TRIGGER admission_identity ON identity.product_admissions;
            DROP TRIGGER membership_identity ON identity.memberships;
            DROP TRIGGER client_identity ON identity.registered_clients;
            DROP TRIGGER product_identity ON identity.products;
            DROP TRIGGER tenant_identity ON identity.tenants;
            DROP FUNCTION identity.reject_owner_change();
            """);

        migrationBuilder.DropForeignKey(
            name: "FK_memberships_tenants_tenant_id",
            schema: "identity",
            table: "memberships");

        migrationBuilder.DropForeignKey(
            name: "FK_memberships_users_user_id",
            schema: "identity",
            table: "memberships");

        migrationBuilder.DropForeignKey(
            name: "FK_organization_branding_tenants_tenant_id",
            schema: "identity",
            table: "organization_branding");

        migrationBuilder.DropForeignKey(
            name: "FK_organization_settings_tenants_tenant_id",
            schema: "identity",
            table: "organization_settings");

        migrationBuilder.DropForeignKey(
            name: "FK_registered_clients_products_tenant_id_product_id",
            schema: "identity",
            table: "registered_clients");

        migrationBuilder.DropTable(
            name: "product_admissions",
            schema: "identity");

        migrationBuilder.DropTable(
            name: "products",
            schema: "identity");

        migrationBuilder.DropTable(
            name: "tenants",
            schema: "identity");

        migrationBuilder.DropIndex(
            name: "IX_registered_clients_tenant_id_product_id",
            schema: "identity",
            table: "registered_clients");

        migrationBuilder.DropIndex(
            name: "IX_organization_settings_tenant_id",
            schema: "identity",
            table: "organization_settings");

        migrationBuilder.DropIndex(
            name: "IX_organization_branding_tenant_id",
            schema: "identity",
            table: "organization_branding");

        migrationBuilder.DropUniqueConstraint(
            name: "AK_memberships_tenant_id_user_id",
            schema: "identity",
            table: "memberships");

        migrationBuilder.DropIndex(
            name: "IX_memberships_user_id",
            schema: "identity",
            table: "memberships");

        migrationBuilder.DropColumn(
            name: "product_id",
            schema: "identity",
            table: "registered_clients");

        migrationBuilder.RenameColumn(
            name: "tenant_id",
            schema: "identity",
            table: "registered_clients",
            newName: "organization_id");

        migrationBuilder.RenameColumn(
            name: "tenant_id",
            schema: "identity",
            table: "memberships",
            newName: "organization_id");

        migrationBuilder.RenameIndex(
            name: "IX_memberships_tenant_id",
            schema: "identity",
            table: "memberships",
            newName: "IX_memberships_organization_id");

        migrationBuilder.AddColumn<Guid>(
            name: "organization_id",
            schema: "identity",
            table: "organization_settings",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

        migrationBuilder.AddColumn<Guid>(
            name: "organization_id",
            schema: "identity",
            table: "organization_branding",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

        migrationBuilder.CreateTable(
            name: "organizations",
            schema: "identity",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                archived_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                archived_by = table.Column<Guid>(type: "uuid", nullable: true),
                created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                created_by = table.Column<Guid>(type: "uuid", nullable: true),
                domain = table.Column<string>(type: "character varying(253)", maxLength: 253, nullable: true),
                is_active = table.Column<bool>(type: "boolean", nullable: false),
                name = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                platform_suspended_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                platform_suspended_by = table.Column<Guid>(type: "uuid", nullable: true),
                platform_suspension_reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                slug = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_organizations", x => x.id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_registered_clients_organization_id",
            schema: "identity",
            table: "registered_clients",
            column: "organization_id");

        migrationBuilder.CreateIndex(
            name: "IX_organization_settings_organization_id",
            schema: "identity",
            table: "organization_settings",
            column: "organization_id",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_organization_settings_tenant_id",
            schema: "identity",
            table: "organization_settings",
            column: "tenant_id");

        migrationBuilder.CreateIndex(
            name: "IX_organization_branding_organization_id",
            schema: "identity",
            table: "organization_branding",
            column: "organization_id",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_organization_branding_tenant_id",
            schema: "identity",
            table: "organization_branding",
            column: "tenant_id");

        migrationBuilder.CreateIndex(
            name: "IX_memberships_user_id_organization_id",
            schema: "identity",
            table: "memberships",
            columns: new[] { "user_id", "organization_id" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_organizations_slug",
            schema: "identity",
            table: "organizations",
            column: "slug",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_organizations_tenant_id",
            schema: "identity",
            table: "organizations",
            column: "tenant_id");

        migrationBuilder.AddForeignKey(
            name: "FK_organization_branding_organizations_organization_id",
            schema: "identity",
            table: "organization_branding",
            column: "organization_id",
            principalSchema: "identity",
            principalTable: "organizations",
            principalColumn: "id",
            onDelete: ReferentialAction.Cascade);

        migrationBuilder.AddForeignKey(
            name: "FK_organization_settings_organizations_organization_id",
            schema: "identity",
            table: "organization_settings",
            column: "organization_id",
            principalSchema: "identity",
            principalTable: "organizations",
            principalColumn: "id",
            onDelete: ReferentialAction.Cascade);
    }
}
