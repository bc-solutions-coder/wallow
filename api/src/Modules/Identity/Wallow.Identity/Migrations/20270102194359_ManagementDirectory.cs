using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Wallow.Identity.Infrastructure.Migrations;

/// <inheritdoc />
public partial class _20270102194359_ManagementDirectory : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "support_requests",
            schema: "identity",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                product_id = table.Column<Guid>(type: "uuid", nullable: false),
                requested_by = table.Column<Guid>(type: "uuid", nullable: false),
                reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                approved_by = table.Column<Guid>(type: "uuid", nullable: true),
                approved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_support_requests", x => x.id);
                table.CheckConstraint("ck_support_review", "requested_at < expires_at AND btrim(reason) <> '' AND ((approved_at IS NULL AND approved_by IS NULL) OR (approved_by IS NOT NULL AND approved_at IS NOT NULL AND approved_by <> requested_by AND approved_at < expires_at))");
                table.ForeignKey(
                    name: "FK_support_requests_products_tenant_id_product_id",
                    columns: x => new { x.tenant_id, x.product_id },
                    principalSchema: "identity",
                    principalTable: "products",
                    principalColumns: new[] { "tenant_id", "id" },
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_support_requests_tenant_id_product_id",
            schema: "identity",
            table: "support_requests",
            columns: new[] { "tenant_id", "product_id" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "support_requests",
            schema: "identity");
    }
}
