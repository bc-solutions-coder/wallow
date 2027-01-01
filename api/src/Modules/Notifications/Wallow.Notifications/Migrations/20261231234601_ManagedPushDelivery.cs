using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Wallow.Notifications.Infrastructure.Migrations;

/// <inheritdoc />
public partial class ManagedPushDelivery : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "profile",
            schema: "notifications",
            table: "tenant_push_configurations",
            type: "character varying(100)",
            maxLength: 100,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "profile_fingerprint",
            schema: "notifications",
            table: "tenant_push_configurations",
            type: "character varying(64)",
            maxLength: 64,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "profile_revision",
            schema: "notifications",
            table: "tenant_push_configurations",
            type: "character varying(100)",
            maxLength: 100,
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "routing_version",
            schema: "notifications",
            table: "tenant_push_configurations",
            type: "uuid",
            nullable: false,
            defaultValueSql: "gen_random_uuid()");

        migrationBuilder.AddColumn<Guid>(
            name: "generation",
            schema: "notifications",
            table: "device_registrations",
            type: "uuid",
            nullable: false,
            defaultValueSql: "gen_random_uuid()");

        // Never guess an owner when old clients recorded aliases for the same Apple token.
        migrationBuilder.Sql("""
            DO $$
            BEGIN
                IF EXISTS (
                    SELECT 1 FROM notifications.device_registrations
                    WHERE token ~ '^[a-fA-F0-9]{64}$'
                    GROUP BY tenant_id, lower(token)
                    HAVING count(*) > 1 AND bool_or(platform = 'Apns')
                ) THEN
                    RAISE EXCEPTION 'Resolve duplicate Apple device token aliases in each organization before upgrading';
                END IF;
            END $$;
            UPDATE notifications.device_registrations SET token = lower(token)
                WHERE platform = 'Apns' AND token ~ '^[a-fA-F0-9]{64}$' AND token <> lower(token);
            ALTER TABLE notifications.device_registrations ADD CONSTRAINT ck_apns_canonical
                CHECK (platform <> 'Apns' OR token !~ '^[a-fA-F0-9]{64}$' OR token = lower(token));
            ALTER TABLE notifications.tenant_push_configurations ADD CONSTRAINT ck_push_credential_source CHECK (
                (profile IS NULL AND profile_revision IS NULL AND profile_fingerprint IS NULL AND encrypted_credentials <> '') OR
                (profile IS NOT NULL AND profile_revision IS NOT NULL AND profile_fingerprint IS NOT NULL AND
                    encrypted_credentials = '' AND platform IN ('Fcm', 'Apns')));
            """);

        migrationBuilder.CreateTable(
            name: "push_operations",
            schema: "notifications",
            columns: table => new
            {
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                source_id = table.Column<Guid>(type: "uuid", nullable: false),
                recipient_id = table.Column<Guid>(type: "uuid", nullable: false),
                notification_type = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                web_keys_unavailable = table.Column<bool>(type: "boolean", nullable: false),
                protected_payload = table.Column<string>(type: "text", nullable: true),
                outcome = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                version = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_push_operations", x => new { x.tenant_id, x.source_id });
            });

        migrationBuilder.CreateTable(
            name: "push_deliveries",
            schema: "notifications",
            columns: table => new
            {
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                source_id = table.Column<Guid>(type: "uuid", nullable: false),
                registration_id = table.Column<Guid>(type: "uuid", nullable: false),
                generation = table.Column<Guid>(type: "uuid", nullable: false),
                platform = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                route_revision = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                reason = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                due_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                attempted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                attempts = table.Column<int>(type: "integer", nullable: false),
                version = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_push_deliveries", x => new { x.tenant_id, x.source_id, x.registration_id });
                table.ForeignKey(
                    name: "FK_push_deliveries_push_operations_tenant_id_source_id",
                    columns: x => new { x.tenant_id, x.source_id },
                    principalSchema: "notifications",
                    principalTable: "push_operations",
                    principalColumns: new[] { "tenant_id", "source_id" },
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_push_deliveries_due",
            schema: "notifications",
            table: "push_deliveries",
            columns: new[] { "due_at", "tenant_id" },
            filter: "due_at IS NOT NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            LOCK TABLE notifications.push_operations, notifications.tenant_push_configurations IN ACCESS EXCLUSIVE MODE;
            DO $$
            BEGIN
                IF EXISTS (SELECT 1 FROM notifications.push_operations) OR
                   EXISTS (SELECT 1 FROM notifications.tenant_push_configurations WHERE profile IS NOT NULL) THEN
                    RAISE EXCEPTION 'Keep push receipts and managed profiles when rolling back';
                END IF;
            END $$;
            """);
        migrationBuilder.Sql("""
            ALTER TABLE notifications.device_registrations DROP CONSTRAINT ck_apns_canonical;
            ALTER TABLE notifications.tenant_push_configurations DROP CONSTRAINT ck_push_credential_source;
            """);
        migrationBuilder.DropTable(
            name: "push_deliveries",
            schema: "notifications");

        migrationBuilder.DropTable(
            name: "push_operations",
            schema: "notifications");

        migrationBuilder.DropColumn(
            name: "profile",
            schema: "notifications",
            table: "tenant_push_configurations");

        migrationBuilder.DropColumn(
            name: "profile_fingerprint",
            schema: "notifications",
            table: "tenant_push_configurations");

        migrationBuilder.DropColumn(
            name: "profile_revision",
            schema: "notifications",
            table: "tenant_push_configurations");

        migrationBuilder.DropColumn(
            name: "routing_version",
            schema: "notifications",
            table: "tenant_push_configurations");

        migrationBuilder.DropColumn(
            name: "generation",
            schema: "notifications",
            table: "device_registrations");
    }
}
