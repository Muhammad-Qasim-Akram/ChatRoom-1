using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ChatRoom.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddRoomTypes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "pair_key",
                table: "chat_room",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "room_type",
                table: "chat_room",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "public");

            migrationBuilder.CreateIndex(
                name: "IX_chat_room_pair_key_direct",
                table: "chat_room",
                column: "pair_key",
                unique: true,
                filter: "room_type = 'direct'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_chat_room_pair_key_direct",
                table: "chat_room");

            migrationBuilder.DropColumn(
                name: "pair_key",
                table: "chat_room");

            migrationBuilder.DropColumn(
                name: "room_type",
                table: "chat_room");
        }
    }
}
