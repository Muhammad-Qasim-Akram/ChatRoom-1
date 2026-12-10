using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ChatRoom.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddCallsAndUsage : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "call_id",
                table: "chat_message",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "message_type",
                table: "chat_message",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "text");

            migrationBuilder.CreateTable(
                name: "call_usage",
                columns: table => new
                {
                    user_id = table.Column<long>(type: "bigint", nullable: false),
                    month_utc = table.Column<DateOnly>(type: "date", nullable: false),
                    participant_minutes = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_call_usage", x => new { x.user_id, x.month_utc });
                    table.ForeignKey(
                        name: "FK_call_usage_auth_user_user_id",
                        column: x => x.user_id,
                        principalTable: "auth_user",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "calls",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    room_id = table.Column<long>(type: "bigint", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    type = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    started_by = table.Column<long>(type: "bigint", nullable: false),
                    started_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    answered_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ended_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    end_reason = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    warning_sent_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_calls", x => x.id);
                    table.ForeignKey(
                        name: "FK_calls_auth_user_started_by",
                        column: x => x.started_by,
                        principalTable: "auth_user",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_calls_chat_room_room_id",
                        column: x => x.room_id,
                        principalTable: "chat_room",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "call_participants",
                columns: table => new
                {
                    call_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<long>(type: "bigint", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    invited_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    answered_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    connected_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    disconnected_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    connected_seconds = table.Column<long>(type: "bigint", nullable: false),
                    removed_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    removed_by = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_call_participants", x => new { x.call_id, x.user_id });
                    table.ForeignKey(
                        name: "FK_call_participants_auth_user_user_id",
                        column: x => x.user_id,
                        principalTable: "auth_user",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_call_participants_calls_call_id",
                        column: x => x.call_id,
                        principalTable: "calls",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_chat_message_call_id",
                table: "chat_message",
                column: "call_id");

            migrationBuilder.CreateIndex(
                name: "IX_call_participants_call_id_status",
                table: "call_participants",
                columns: new[] { "call_id", "status" });

            migrationBuilder.CreateIndex(
                name: "IX_call_participants_user_active",
                table: "call_participants",
                column: "user_id",
                unique: true,
                filter: "status IN ('ringing', 'joined')");

            migrationBuilder.CreateIndex(
                name: "IX_calls_room_active",
                table: "calls",
                column: "room_id",
                unique: true,
                filter: "status IN ('ringing', 'active')");

            migrationBuilder.CreateIndex(
                name: "IX_calls_room_id_started_at",
                table: "calls",
                columns: new[] { "room_id", "started_at" });

            migrationBuilder.CreateIndex(
                name: "IX_calls_started_by",
                table: "calls",
                column: "started_by");

            migrationBuilder.CreateIndex(
                name: "IX_calls_status",
                table: "calls",
                column: "status");

            migrationBuilder.AddForeignKey(
                name: "FK_chat_message_calls_call_id",
                table: "chat_message",
                column: "call_id",
                principalTable: "calls",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_chat_message_calls_call_id",
                table: "chat_message");

            migrationBuilder.DropTable(
                name: "call_participants");

            migrationBuilder.DropTable(
                name: "call_usage");

            migrationBuilder.DropTable(
                name: "calls");

            migrationBuilder.DropIndex(
                name: "IX_chat_message_call_id",
                table: "chat_message");

            migrationBuilder.DropColumn(
                name: "call_id",
                table: "chat_message");

            migrationBuilder.DropColumn(
                name: "message_type",
                table: "chat_message");
        }
    }
}
