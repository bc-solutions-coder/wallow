using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Wallow.Storage.Infrastructure.Migrations;

/// <inheritdoc />
public partial class _20270102193228_ProductStorage : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DO $$
            BEGIN
                IF EXISTS (SELECT 1 FROM storage.buckets) THEN
                    RAISE EXCEPTION 'Storage ownership requires a fresh installation. Export development files before reseeding.';
                END IF;
            END $$;
            """);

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

        migrationBuilder.DropIndex(
            name: "ix_storage_buckets_tenant_name",
            schema: "storage",
            table: "buckets");

        migrationBuilder.AddColumn<string>(
            name: "owner_subject",
            schema: "storage",
            table: "files",
            type: "character varying(44)",
            maxLength: 44,
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<Guid>(
            name: "partition_id",
            schema: "storage",
            table: "files",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

        migrationBuilder.AddColumn<Guid>(
            name: "product_id",
            schema: "storage",
            table: "files",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "owner_subject",
            schema: "storage",
            table: "buckets",
            type: "character varying(44)",
            maxLength: 44,
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<Guid>(
            name: "partition_id",
            schema: "storage",
            table: "buckets",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

        migrationBuilder.AddColumn<Guid>(
            name: "product_id",
            schema: "storage",
            table: "buckets",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddUniqueConstraint(
            name: "AK_buckets_tenant_id_partition_id_owner_subject_id",
            schema: "storage",
            table: "buckets",
            columns: new[] { "tenant_id", "partition_id", "owner_subject", "id" });

        migrationBuilder.CreateIndex(
            name: "IX_files_tenant_id_partition_id_owner_subject_bucket_id",
            schema: "storage",
            table: "files",
            columns: new[] { "tenant_id", "partition_id", "owner_subject", "bucket_id" });

        migrationBuilder.AddCheckConstraint(
            name: "ck_files_partition",
            schema: "storage",
            table: "files",
            sql: "partition_id = COALESCE(product_id, '00000000-0000-0000-0000-000000000000') AND (product_id IS NULL OR product_id <> '00000000-0000-0000-0000-000000000000')");

        migrationBuilder.CreateIndex(
            name: "ix_storage_buckets_partition_name",
            schema: "storage",
            table: "buckets",
            columns: new[] { "tenant_id", "partition_id", "name" },
            unique: true);

        migrationBuilder.AddCheckConstraint(
            name: "ck_buckets_partition",
            schema: "storage",
            table: "buckets",
            sql: "partition_id = COALESCE(product_id, '00000000-0000-0000-0000-000000000000') AND (product_id IS NULL OR product_id <> '00000000-0000-0000-0000-000000000000')");

        migrationBuilder.AddCheckConstraint(
            name: "ck_buckets_subject",
            schema: "storage",
            table: "buckets",
            sql: "(access = 'Public' AND owner_subject = '') OR (access = 'Private' AND (owner_subject LIKE 'user:%' OR owner_subject LIKE 'machine:%'))");

        migrationBuilder.AddForeignKey(
            name: "FK_files_buckets_tenant_id_partition_id_owner_subject_bucket_id",
            schema: "storage",
            table: "files",
            columns: new[] { "tenant_id", "partition_id", "owner_subject", "bucket_id" },
            principalSchema: "storage",
            principalTable: "buckets",
            principalColumns: new[] { "tenant_id", "partition_id", "owner_subject", "id" },
            onDelete: ReferentialAction.Restrict);

        // Database enforcement also covers set-based changes outside SaveChanges.
        migrationBuilder.Sql("""
            CREATE FUNCTION storage.reject_owner_change() RETURNS trigger
            LANGUAGE plpgsql AS $$
            BEGIN
                RAISE EXCEPTION 'Storage ownership and object keys are immutable.' USING ERRCODE = '23514';
            END $$;

            CREATE TRIGGER guard_bucket_owner BEFORE UPDATE ON storage.buckets
                FOR EACH ROW WHEN (
                    (OLD.id, OLD.tenant_id, OLD.product_id, OLD.partition_id, OLD.owner_subject) IS DISTINCT FROM
                    (NEW.id, NEW.tenant_id, NEW.product_id, NEW.partition_id, NEW.owner_subject))
                EXECUTE FUNCTION storage.reject_owner_change();

            CREATE TRIGGER guard_file_owner BEFORE UPDATE ON storage.files
                FOR EACH ROW WHEN (
                    (OLD.id, OLD.tenant_id, OLD.product_id, OLD.partition_id, OLD.owner_subject, OLD.bucket_id, OLD.storage_key, OLD.uploaded_by)
                    IS DISTINCT FROM
                    (NEW.id, NEW.tenant_id, NEW.product_id, NEW.partition_id, NEW.owner_subject, NEW.bucket_id, NEW.storage_key, NEW.uploaded_by))
                EXECUTE FUNCTION storage.reject_owner_change();
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DO $$
            BEGIN
                IF EXISTS (SELECT 1 FROM storage.buckets) THEN
                    RAISE EXCEPTION 'Cannot discard ownership on a populated storage installation.';
                END IF;
            END $$;
            DROP TRIGGER guard_file_owner ON storage.files;
            DROP TRIGGER guard_bucket_owner ON storage.buckets;
            DROP FUNCTION storage.reject_owner_change();
            """);

        migrationBuilder.DropForeignKey(
            name: "FK_files_buckets_tenant_id_partition_id_owner_subject_bucket_id",
            schema: "storage",
            table: "files");

        migrationBuilder.DropIndex(
            name: "IX_files_tenant_id_partition_id_owner_subject_bucket_id",
            schema: "storage",
            table: "files");

        migrationBuilder.DropCheckConstraint(
            name: "ck_files_partition",
            schema: "storage",
            table: "files");

        migrationBuilder.DropUniqueConstraint(
            name: "AK_buckets_tenant_id_partition_id_owner_subject_id",
            schema: "storage",
            table: "buckets");

        migrationBuilder.DropIndex(
            name: "ix_storage_buckets_partition_name",
            schema: "storage",
            table: "buckets");

        migrationBuilder.DropCheckConstraint(
            name: "ck_buckets_partition",
            schema: "storage",
            table: "buckets");

        migrationBuilder.DropCheckConstraint(
            name: "ck_buckets_subject",
            schema: "storage",
            table: "buckets");

        migrationBuilder.DropColumn(
            name: "owner_subject",
            schema: "storage",
            table: "files");

        migrationBuilder.DropColumn(
            name: "partition_id",
            schema: "storage",
            table: "files");

        migrationBuilder.DropColumn(
            name: "product_id",
            schema: "storage",
            table: "files");

        migrationBuilder.DropColumn(
            name: "owner_subject",
            schema: "storage",
            table: "buckets");

        migrationBuilder.DropColumn(
            name: "partition_id",
            schema: "storage",
            table: "buckets");

        migrationBuilder.DropColumn(
            name: "product_id",
            schema: "storage",
            table: "buckets");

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

        migrationBuilder.CreateIndex(
            name: "ix_storage_buckets_tenant_name",
            schema: "storage",
            table: "buckets",
            columns: new[] { "tenant_id", "name" },
            unique: true);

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
}
