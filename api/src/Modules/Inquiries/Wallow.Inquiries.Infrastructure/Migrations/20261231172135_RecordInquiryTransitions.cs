using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Wallow.Inquiries.Infrastructure.Migrations;

/// <inheritdoc />
public partial class RecordInquiryTransitions : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "status_transitions",
            schema: "inquiries",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                inquiry_id = table.Column<Guid>(type: "uuid", nullable: false),
                old_status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                new_status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                changed_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                submitter_id = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_status_transitions", x => x.id);
                table.ForeignKey(
                    name: "FK_status_transitions_inquiries_inquiry_id",
                    column: x => x.inquiry_id,
                    principalSchema: "inquiries",
                    principalTable: "inquiries",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_status_transitions_inquiry_id",
            schema: "inquiries",
            table: "status_transitions",
            column: "inquiry_id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            LOCK TABLE inquiries.status_transitions IN ACCESS EXCLUSIVE MODE;
            DO $$
            BEGIN
                IF EXISTS (SELECT 1 FROM inquiries.status_transitions) THEN
                    RAISE EXCEPTION 'Cannot drop committed inquiry transitions needed for notification verification';
                END IF;
            END $$;
            """);

        migrationBuilder.DropTable(
            name: "status_transitions",
            schema: "inquiries");
    }
}
