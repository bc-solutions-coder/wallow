using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Wallow.Identity.Infrastructure.Migrations;

/// <inheritdoc />
public partial class _20270102193334_FirstRun : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "installation",
            schema: "identity",
            columns: table => new
            {
                id = table.Column<int>(type: "integer", nullable: false),
                default_tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                seed_name = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                installed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_installation", x => x.id);
                table.CheckConstraint("ck_single_installation", "id = 1");
                table.ForeignKey(
                    name: "FK_installation_tenants_default_tenant_id",
                    column: x => x.default_tenant_id,
                    principalSchema: "identity",
                    principalTable: "tenants",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "platform_operators",
            schema: "identity",
            columns: table => new
            {
                user_id = table.Column<Guid>(type: "uuid", nullable: false),
                appointed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_platform_operators", x => x.user_id);
                table.ForeignKey(
                    name: "FK_platform_operators_users_user_id",
                    column: x => x.user_id,
                    principalSchema: "identity",
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_installation_default_tenant_id",
            schema: "identity",
            table: "installation",
            column: "default_tenant_id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "installation",
            schema: "identity");

        migrationBuilder.DropTable(
            name: "platform_operators",
            schema: "identity");
    }
}
