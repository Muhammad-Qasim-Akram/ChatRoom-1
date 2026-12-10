using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ChatRoom.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddProfileAndSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "avatar_file_id",
                table: "auth_user",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "display_name",
                table: "auth_user",
                type: "character varying(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<DateTime>(
                name: "last_seen_at",
                table: "auth_user",
                type: "timestamp with time zone",
                nullable: true);

            // Backfill display_name from username for existing rows
            migrationBuilder.Sql("UPDATE auth_user SET display_name = username WHERE display_name = ''");

            migrationBuilder.CreateTable(
                name: "user_settings",
                columns: table => new
                {
                    user_id = table.Column<long>(type: "bigint", nullable: false),
                    discoverable = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    add_to_groups = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false, defaultValue: "contacts"),
                    require_message_approval = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    show_online = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    read_receipts = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    notify_sounds = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    notify_desktop = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    notify_mentions_only = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    theme = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false, defaultValue: "system"),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_user_settings", x => x.user_id);
                    table.ForeignKey(
                        name: "FK_user_settings_auth_user_user_id",
                        column: x => x.user_id,
                        principalTable: "auth_user",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "user_settings");

            migrationBuilder.DropColumn(
                name: "avatar_file_id",
                table: "auth_user");

            migrationBuilder.DropColumn(
                name: "display_name",
                table: "auth_user");

            migrationBuilder.DropColumn(
                name: "last_seen_at",
                table: "auth_user");
        }
    }
}
