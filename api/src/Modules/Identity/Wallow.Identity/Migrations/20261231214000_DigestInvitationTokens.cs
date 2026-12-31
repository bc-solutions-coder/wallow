using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Wallow.Identity.Infrastructure.Migrations;

/// <inheritdoc />
public partial class DigestInvitationTokens : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Existing bearer links must still resolve after the cutover. PostgreSQL's
        // UTF-8 digest has exactly the same representation as Invitation.Digest.
        migrationBuilder.Sql("""
            LOCK TABLE identity.invitations IN ACCESS EXCLUSIVE MODE;
            UPDATE identity.invitations SET token = encode(sha256(convert_to(token, 'UTF8')), 'hex');
            """);
        migrationBuilder.AddCheckConstraint(
            name: "CK_invitations_token_digest",
            schema: "identity",
            table: "invitations",
            sql: "token ~ '^[0-9a-f]{64}$'");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Restoring an old reader against digest rows would let a database value act
        // as a bearer token. Refuse downgrade until an operator has retired all rows.
        migrationBuilder.Sql("""
            LOCK TABLE identity.invitations IN ACCESS EXCLUSIVE MODE;
            DO $$
            BEGIN
                IF EXISTS (SELECT 1 FROM identity.invitations) THEN
                    RAISE EXCEPTION 'Cannot downgrade protected invitation tokens with existing invitations';
                END IF;
            END $$;
            """);
        migrationBuilder.DropCheckConstraint(
            name: "CK_invitations_token_digest",
            schema: "identity",
            table: "invitations");
    }
}
