using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Wallow.Notifications.Infrastructure.Migrations;

/// <inheritdoc />
public partial class ManagedWelcomeSms : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "sms_budgets",
            schema: "notifications",
            columns: table => new
            {
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                day = table.Column<DateOnly>(type: "date", nullable: false),
                reserved = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_sms_budgets", x => new { x.tenant_id, x.day });
            });

        migrationBuilder.CreateTable(
            name: "welcome_sms",
            schema: "notifications",
            columns: table => new
            {
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                event_id = table.Column<Guid>(type: "uuid", nullable: false),
                expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                protected_payload = table.Column<string>(type: "text", nullable: true),
                route_revision = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                segments = table.Column<int>(type: "integer", nullable: false),
                status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                reason = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                due_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                attempted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                attempts = table.Column<int>(type: "integer", nullable: false),
                version = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_welcome_sms", x => new { x.tenant_id, x.event_id });
            });

        migrationBuilder.CreateIndex(
            name: "ix_welcome_sms_due",
            schema: "notifications",
            table: "welcome_sms",
            columns: new[] { "tenant_id", "due_at" },
            filter: "due_at IS NOT NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            LOCK TABLE notifications.welcome_sms, notifications.sms_budgets IN ACCESS EXCLUSIVE MODE;
            DO $$
            BEGIN
                IF EXISTS (SELECT 1 FROM notifications.welcome_sms) OR EXISTS (SELECT 1 FROM notifications.sms_budgets) THEN
                    RAISE EXCEPTION 'Keep welcome SMS receipts and budgets when rolling back';
                END IF;
            END $$;
            """);
        migrationBuilder.DropTable(
            name: "sms_budgets",
            schema: "notifications");

        migrationBuilder.DropTable(
            name: "welcome_sms",
            schema: "notifications");
    }
}
