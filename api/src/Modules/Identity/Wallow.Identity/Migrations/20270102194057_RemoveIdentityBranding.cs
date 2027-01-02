using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Wallow.Identity.Infrastructure.Migrations;

/// <inheritdoc />
public partial class _20270102194057_RemoveIdentityBranding : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "organization_branding",
            schema: "identity");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "organization_branding",
            schema: "identity",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                accent_color = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                created_by = table.Column<Guid>(type: "uuid", nullable: true),
                logo_url = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                primary_color = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                updated_by = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_organization_branding", x => x.id);
                table.ForeignKey(
                    name: "FK_organization_branding_tenants_tenant_id",
                    column: x => x.tenant_id,
                    principalSchema: "identity",
                    principalTable: "tenants",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_organization_branding_tenant_id",
            schema: "identity",
            table: "organization_branding",
            column: "tenant_id",
            unique: true);
    }
}
