using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Wallow.Notifications.Infrastructure.Migrations;

/// <inheritdoc />
public partial class _20261231213208_PlatformIdentityMail : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "platform_email_messages",
            schema: "notifications",
            columns: table => new
            {
                operation_id = table.Column<Guid>(type: "uuid", nullable: false),
                protected_destination = table.Column<string>(type: "text", nullable: false),
                route_revision = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                due_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                attempted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                retry_count = table.Column<int>(type: "integer", nullable: false),
                failure_reason = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                version = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_platform_email_messages", x => x.operation_id);
            });

        migrationBuilder.CreateIndex(
            name: "ix_platform_email_due",
            schema: "notifications",
            table: "platform_email_messages",
            column: "due_at",
            filter: "due_at IS NOT NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            LOCK TABLE notifications.platform_email_messages IN ACCESS EXCLUSIVE MODE;
            DO $$
            BEGIN
                IF EXISTS (SELECT 1 FROM notifications.platform_email_messages) THEN
                    RAISE EXCEPTION 'Keep platform delivery receipts when rolling back';
                END IF;
            END $$;
            """);
        migrationBuilder.DropTable(
            name: "platform_email_messages",
            schema: "notifications");
    }
}
