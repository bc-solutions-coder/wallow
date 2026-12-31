using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Wallow.Inquiries.Infrastructure.Migrations;

/// <inheritdoc />
public partial class _20261231212926_CaptureInquiryNotices : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "notices",
            schema: "inquiries",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                inquiry_id = table.Column<Guid>(type: "uuid", nullable: false),
                occurred_at_ticks = table.Column<long>(type: "bigint", nullable: false),
                comment_id = table.Column<Guid>(type: "uuid", nullable: true),
                submitter_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                admin_audience_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_notices", x => x.id);
                table.ForeignKey(
                    name: "FK_notices_inquiries_inquiry_id",
                    column: x => x.inquiry_id,
                    principalSchema: "inquiries",
                    principalTable: "inquiries",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_notices_inquiry_comments_comment_id",
                    column: x => x.comment_id,
                    principalSchema: "inquiries",
                    principalTable: "inquiry_comments",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_notices_comment_id",
            schema: "inquiries",
            table: "notices",
            column: "comment_id");

        migrationBuilder.CreateIndex(
            name: "IX_notices_inquiry_id",
            schema: "inquiries",
            table: "notices",
            column: "inquiry_id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            LOCK TABLE inquiries.notices IN ACCESS EXCLUSIVE MODE;
            DO $$
            BEGIN
                IF EXISTS (SELECT 1 FROM inquiries.notices) THEN
                    RAISE EXCEPTION 'Cannot drop committed inquiry notification receipts';
                END IF;
            END $$;
            """);

        migrationBuilder.DropTable(
            name: "notices",
            schema: "inquiries");
    }
}
