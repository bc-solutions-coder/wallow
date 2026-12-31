using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Wallow.Notifications.Infrastructure.Migrations;

/// <inheritdoc />
public partial class ManagedEmailDelivery : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<string>(
            name: "to_address",
            schema: "notifications",
            table: "email_messages",
            type: "character varying(256)",
            maxLength: 256,
            nullable: true,
            oldClrType: typeof(string),
            oldType: "character varying(256)",
            oldMaxLength: 256);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "attempted_at",
            schema: "notifications",
            table: "email_messages",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "destination_key",
            schema: "notifications",
            table: "email_messages",
            type: "character varying(64)",
            maxLength: 64,
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "due_at",
            schema: "notifications",
            table: "email_messages",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "expires_at",
            schema: "notifications",
            table: "email_messages",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "operation_id",
            schema: "notifications",
            table: "email_messages",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "protected_recipient",
            schema: "notifications",
            table: "email_messages",
            type: "text",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "route_revision",
            schema: "notifications",
            table: "email_messages",
            type: "character varying(64)",
            maxLength: 64,
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "version",
            schema: "notifications",
            table: "email_messages",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "email_operations",
            schema: "notifications",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                source_id = table.Column<Guid>(type: "uuid", nullable: false),
                purpose = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_email_operations", x => new { x.tenant_id, x.id });
            });

        migrationBuilder.CreateIndex(
            name: "IX_email_messages_tenant_id_operation_id_destination_key",
            schema: "notifications",
            table: "email_messages",
            columns: new[] { "tenant_id", "operation_id", "destination_key" },
            unique: true,
            filter: "operation_id IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_email_messages_tenant_id_status_due_at",
            schema: "notifications",
            table: "email_messages",
            columns: new[] { "tenant_id", "status", "due_at" },
            filter: "due_at IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "ux_email_operation_source",
            schema: "notifications",
            table: "email_operations",
            columns: new[] { "tenant_id", "source_id", "purpose" },
            unique: true);

        migrationBuilder.AddForeignKey(
            name: "FK_email_messages_email_operations_tenant_id_operation_id",
            schema: "notifications",
            table: "email_messages",
            columns: new[] { "tenant_id", "operation_id" },
            principalSchema: "notifications",
            principalTable: "email_operations",
            principalColumns: new[] { "tenant_id", "id" },
            onDelete: ReferentialAction.Restrict);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // A downgrade must never turn protected work into legacy SMTP rows or discard replay receipts.
        migrationBuilder.Sql("""
            LOCK TABLE notifications.email_operations, notifications.email_messages IN ACCESS EXCLUSIVE MODE;
            DO $$
            BEGIN
                IF EXISTS (SELECT 1 FROM notifications.email_operations)
                   OR EXISTS (SELECT 1 FROM notifications.email_messages WHERE operation_id IS NOT NULL) THEN
                    RAISE EXCEPTION 'Managed email receipts exist. Pause dispatch and retain the compatible schema.';
                END IF;
            END $$;
            """);

        migrationBuilder.DropForeignKey(
            name: "FK_email_messages_email_operations_tenant_id_operation_id",
            schema: "notifications",
            table: "email_messages");

        migrationBuilder.DropTable(
            name: "email_operations",
            schema: "notifications");

        migrationBuilder.DropIndex(
            name: "IX_email_messages_tenant_id_operation_id_destination_key",
            schema: "notifications",
            table: "email_messages");

        migrationBuilder.DropIndex(
            name: "IX_email_messages_tenant_id_status_due_at",
            schema: "notifications",
            table: "email_messages");

        migrationBuilder.DropColumn(
            name: "attempted_at",
            schema: "notifications",
            table: "email_messages");

        migrationBuilder.DropColumn(
            name: "destination_key",
            schema: "notifications",
            table: "email_messages");

        migrationBuilder.DropColumn(
            name: "due_at",
            schema: "notifications",
            table: "email_messages");

        migrationBuilder.DropColumn(
            name: "expires_at",
            schema: "notifications",
            table: "email_messages");

        migrationBuilder.DropColumn(
            name: "operation_id",
            schema: "notifications",
            table: "email_messages");

        migrationBuilder.DropColumn(
            name: "protected_recipient",
            schema: "notifications",
            table: "email_messages");

        migrationBuilder.DropColumn(
            name: "route_revision",
            schema: "notifications",
            table: "email_messages");

        migrationBuilder.DropColumn(
            name: "version",
            schema: "notifications",
            table: "email_messages");

        migrationBuilder.AlterColumn<string>(
            name: "to_address",
            schema: "notifications",
            table: "email_messages",
            type: "character varying(256)",
            maxLength: 256,
            nullable: false,
            oldClrType: typeof(string),
            oldType: "character varying(256)",
            oldMaxLength: 256,
            oldNullable: true);
    }
}
