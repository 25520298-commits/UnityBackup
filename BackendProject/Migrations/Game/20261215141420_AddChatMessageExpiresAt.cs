using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GameBackend.Migrations.Game
{
    /// <inheritdoc />
    public partial class AddChatMessageExpiresAt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "ExpiresAt",
                table: "ChatMessages",
                type: "timestamp with time zone",
                nullable: false,
                defaultValueSql: "NOW() + INTERVAL '7 days'");

            migrationBuilder.CreateIndex(
                name: "IX_ChatMessages_ExpiresAt",
                table: "ChatMessages",
                column: "ExpiresAt");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ChatMessages_ExpiresAt",
                table: "ChatMessages");

            migrationBuilder.DropColumn(
                name: "ExpiresAt",
                table: "ChatMessages");
        }
    }
}
