using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Wallow.Identity.Infrastructure.Migrations;

/// <inheritdoc />
public partial class _20270102195855_ProductEnrollment : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "enrollment",
            schema: "identity",
            table: "products",
            type: "character varying(16)",
            maxLength: 16,
            nullable: false,
            defaultValue: "invite");

        migrationBuilder.AddColumn<Guid>(
            name: "product_id",
            schema: "identity",
            table: "invitations",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "role",
            schema: "identity",
            table: "invitations",
            type: "character varying(64)",
            maxLength: 64,
            nullable: false,
            defaultValue: "member");

        migrationBuilder.CreateTable(
            name: "product_join_requests",
            schema: "identity",
            columns: table => new
            {
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                product_id = table.Column<Guid>(type: "uuid", nullable: false),
                user_id = table.Column<Guid>(type: "uuid", nullable: false),
                requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_product_join_requests", x => new { x.tenant_id, x.product_id, x.user_id });
                table.ForeignKey(
                    name: "FK_product_join_requests_products_tenant_id_product_id",
                    columns: x => new { x.tenant_id, x.product_id },
                    principalSchema: "identity",
                    principalTable: "products",
                    principalColumns: new[] { "tenant_id", "id" },
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_product_join_requests_users_user_id",
                    column: x => x.user_id,
                    principalSchema: "identity",
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_invitations_tenant_id_product_id",
            schema: "identity",
            table: "invitations",
            columns: new[] { "tenant_id", "product_id" });

        migrationBuilder.CreateIndex(
            name: "IX_product_join_requests_user_id",
            schema: "identity",
            table: "product_join_requests",
            column: "user_id");

        migrationBuilder.AddForeignKey(
            name: "FK_invitations_products_tenant_id_product_id",
            schema: "identity",
            table: "invitations",
            columns: new[] { "tenant_id", "product_id" },
            principalSchema: "identity",
            principalTable: "products",
            principalColumns: new[] { "tenant_id", "id" },
            onDelete: ReferentialAction.Cascade);

        migrationBuilder.AddForeignKey(
            name: "FK_invitations_tenants_tenant_id",
            schema: "identity",
            table: "invitations",
            column: "tenant_id",
            principalSchema: "identity",
            principalTable: "tenants",
            principalColumn: "id",
            onDelete: ReferentialAction.Cascade);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_invitations_products_tenant_id_product_id",
            schema: "identity",
            table: "invitations");

        migrationBuilder.DropForeignKey(
            name: "FK_invitations_tenants_tenant_id",
            schema: "identity",
            table: "invitations");

        migrationBuilder.DropTable(
            name: "product_join_requests",
            schema: "identity");

        migrationBuilder.DropIndex(
            name: "IX_invitations_tenant_id_product_id",
            schema: "identity",
            table: "invitations");

        migrationBuilder.DropColumn(
            name: "enrollment",
            schema: "identity",
            table: "products");

        migrationBuilder.DropColumn(
            name: "product_id",
            schema: "identity",
            table: "invitations");

        migrationBuilder.DropColumn(
            name: "role",
            schema: "identity",
            table: "invitations");
    }
}
