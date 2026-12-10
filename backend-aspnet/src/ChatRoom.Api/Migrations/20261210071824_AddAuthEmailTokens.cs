using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ChatRoom.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddAuthEmailTokens : Migration
    {
        /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_refresh_tokens_user_id",
            table: "refresh_tokens");

        migrationBuilder.AddColumn<string>(
            name: "ip",
            table: "refresh_tokens",
            type: "character varying(45)",
            maxLength: 45,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "user_agent",
            table: "refresh_tokens",
            type: "character varying(512)",
            maxLength: 512,
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "email_verified_at",
            table: "auth_user",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "normalized_email",
            table: "auth_user",
            type: "character varying(254)",
            maxLength: 254,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "normalized_username",
            table: "auth_user",
            type: "character varying(150)",
            maxLength: 150,
            nullable: true);

        // Populate normalized fields
        migrationBuilder.Sql(@"
            UPDATE auth_user
            SET normalized_username = LOWER(username),
                normalized_email = LOWER(email)
            WHERE normalized_username IS NULL OR normalized_email IS NULL;
        ");

        // Detect and report duplicate normalized usernames/emails
        migrationBuilder.Sql(@"
            DO $$
            DECLARE
                dup_usernames RECORD;
                dup_emails RECORD;
            BEGIN
                FOR dup_usernames IN
                    SELECT normalized_username, COUNT(*) as cnt
                    FROM auth_user
                    GROUP BY normalized_username
                    HAVING COUNT(*) > 1
                LOOP
                    RAISE NOTICE 'Duplicate normalized_username found: % (count: %)', dup_usernames.normalized_username, dup_usernames.cnt;
                END LOOP;

                FOR dup_emails IN
                    SELECT normalized_email, COUNT(*) as cnt
                    FROM auth_user
                    GROUP BY normalized_email
                    HAVING COUNT(*) > 1
                LOOP
                    RAISE NOTICE 'Duplicate normalized_email found: % (count: %)', dup_emails.normalized_email, dup_emails.cnt;
                END LOOP;
            END $$;
        ");

        // Make columns NOT NULL after population
        migrationBuilder.AlterColumn<string>(
            name: "normalized_email",
            table: "auth_user",
            type: "character varying(254)",
            maxLength: 254,
            nullable: false,
            defaultValue: "",
            oldClrType: typeof(string),
            oldType: "character varying(254)",
            oldMaxLength: 254,
            oldNullable: true);

        migrationBuilder.AlterColumn<string>(
            name: "normalized_username",
            table: "auth_user",
            type: "character varying(150)",
            maxLength: 150,
            nullable: false,
            defaultValue: "",
            oldClrType: typeof(string),
            oldType: "character varying(150)",
            oldMaxLength: 150,
            oldNullable: true);

        migrationBuilder.CreateTable(
            name: "email_tokens",
            columns: table => new
            {
                id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                user_id = table.Column<long>(type: "bigint", nullable: false),
                purpose = table.Column<int>(type: "integer", nullable: false),
                token_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                expires_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                used_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                attempts = table.Column<int>(type: "integer", nullable: false),
                created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_email_tokens", x => x.id);
                table.ForeignKey(
                    name: "FK_email_tokens_auth_user_user_id",
                    column: x => x.user_id,
                    principalTable: "auth_user",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_refresh_tokens_user_id_ip",
            table: "refresh_tokens",
            columns: new[] { "user_id", "ip" });

        migrationBuilder.CreateIndex(
            name: "IX_auth_user_normalized_email",
            table: "auth_user",
            column: "normalized_email",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_auth_user_normalized_username",
            table: "auth_user",
            column: "normalized_username",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_email_tokens_token_hash",
            table: "email_tokens",
            column: "token_hash",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_email_tokens_user_id_purpose",
            table: "email_tokens",
            columns: new[] { "user_id", "purpose" });
    }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "email_tokens");

            migrationBuilder.DropIndex(
                name: "IX_refresh_tokens_user_id_ip",
                table: "refresh_tokens");

            migrationBuilder.DropIndex(
                name: "IX_auth_user_normalized_email",
                table: "auth_user");

            migrationBuilder.DropIndex(
                name: "IX_auth_user_normalized_username",
                table: "auth_user");

            migrationBuilder.DropColumn(
                name: "ip",
                table: "refresh_tokens");

            migrationBuilder.DropColumn(
                name: "user_agent",
                table: "refresh_tokens");

            migrationBuilder.DropColumn(
                name: "email_verified_at",
                table: "auth_user");

            migrationBuilder.DropColumn(
                name: "normalized_email",
                table: "auth_user");

            migrationBuilder.DropColumn(
                name: "normalized_username",
                table: "auth_user");

            migrationBuilder.CreateIndex(
                name: "IX_refresh_tokens_user_id",
                table: "refresh_tokens",
                column: "user_id");
        }
    }
}
