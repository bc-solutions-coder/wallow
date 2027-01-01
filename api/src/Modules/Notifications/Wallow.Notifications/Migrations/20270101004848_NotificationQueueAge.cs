using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Wallow.Notifications.Infrastructure.Migrations;

/// <inheritdoc />
public partial class NotificationQueueAge : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "queued_at",
            schema: "notifications",
            table: "welcome_sms",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "CURRENT_TIMESTAMP");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "queued_at",
            schema: "notifications",
            table: "platform_email_messages",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "CURRENT_TIMESTAMP");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "queued_at",
            schema: "notifications",
            table: "welcome_sms");

        migrationBuilder.DropColumn(
            name: "queued_at",
            schema: "notifications",
            table: "platform_email_messages");
    }
}
