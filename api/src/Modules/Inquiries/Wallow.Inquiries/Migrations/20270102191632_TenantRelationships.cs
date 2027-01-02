using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Wallow.Inquiries.Infrastructure.Migrations;

/// <inheritdoc />
public partial class _20270102191632_TenantRelationships : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_inquiry_comments_inquiries_inquiry_id",
            schema: "inquiries",
            table: "inquiry_comments");

        migrationBuilder.AddUniqueConstraint(
            name: "AK_inquiries_tenant_id_id",
            schema: "inquiries",
            table: "inquiries",
            columns: new[] { "tenant_id", "id" });

        migrationBuilder.CreateIndex(
            name: "IX_inquiry_comments_tenant_id_inquiry_id",
            schema: "inquiries",
            table: "inquiry_comments",
            columns: new[] { "tenant_id", "inquiry_id" });

        migrationBuilder.AddForeignKey(
            name: "FK_inquiry_comments_inquiries_tenant_id_inquiry_id",
            schema: "inquiries",
            table: "inquiry_comments",
            columns: new[] { "tenant_id", "inquiry_id" },
            principalSchema: "inquiries",
            principalTable: "inquiries",
            principalColumns: new[] { "tenant_id", "id" },
            onDelete: ReferentialAction.Cascade);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_inquiry_comments_inquiries_tenant_id_inquiry_id",
            schema: "inquiries",
            table: "inquiry_comments");

        migrationBuilder.DropIndex(
            name: "IX_inquiry_comments_tenant_id_inquiry_id",
            schema: "inquiries",
            table: "inquiry_comments");

        migrationBuilder.DropUniqueConstraint(
            name: "AK_inquiries_tenant_id_id",
            schema: "inquiries",
            table: "inquiries");

        migrationBuilder.AddForeignKey(
            name: "FK_inquiry_comments_inquiries_inquiry_id",
            schema: "inquiries",
            table: "inquiry_comments",
            column: "inquiry_id",
            principalSchema: "inquiries",
            principalTable: "inquiries",
            principalColumn: "id",
            onDelete: ReferentialAction.Cascade);
    }
}
