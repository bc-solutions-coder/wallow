using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Wallow.Storage.Infrastructure.Migrations;

/// <inheritdoc />
public partial class _20270102191852_TenantRelationships : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_files_buckets_bucket_id",
            schema: "storage",
            table: "files");

        migrationBuilder.AddUniqueConstraint(
            name: "AK_buckets_tenant_id_id",
            schema: "storage",
            table: "buckets",
            columns: new[] { "tenant_id", "id" });

        migrationBuilder.CreateIndex(
            name: "IX_files_tenant_id_bucket_id",
            schema: "storage",
            table: "files",
            columns: new[] { "tenant_id", "bucket_id" });

        migrationBuilder.AddForeignKey(
            name: "FK_files_buckets_tenant_id_bucket_id",
            schema: "storage",
            table: "files",
            columns: new[] { "tenant_id", "bucket_id" },
            principalSchema: "storage",
            principalTable: "buckets",
            principalColumns: new[] { "tenant_id", "id" },
            onDelete: ReferentialAction.Restrict);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_files_buckets_tenant_id_bucket_id",
            schema: "storage",
            table: "files");

        migrationBuilder.DropIndex(
            name: "IX_files_tenant_id_bucket_id",
            schema: "storage",
            table: "files");

        migrationBuilder.DropUniqueConstraint(
            name: "AK_buckets_tenant_id_id",
            schema: "storage",
            table: "buckets");

        migrationBuilder.AddForeignKey(
            name: "FK_files_buckets_bucket_id",
            schema: "storage",
            table: "files",
            column: "bucket_id",
            principalSchema: "storage",
            principalTable: "buckets",
            principalColumn: "id",
            onDelete: ReferentialAction.Restrict);
    }
}
