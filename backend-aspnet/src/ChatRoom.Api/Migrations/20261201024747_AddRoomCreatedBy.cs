using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ChatRoom.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddRoomCreatedBy : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "created_by",
                table: "chat_room",
                type: "bigint",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "created_by",
                table: "chat_room");
        }
    }
}
