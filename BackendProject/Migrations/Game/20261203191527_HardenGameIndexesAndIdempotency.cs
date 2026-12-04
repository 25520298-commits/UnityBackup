using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GameBackend.Migrations.Game
{
    /// <inheritdoc />
    public partial class HardenGameIndexesAndIdempotency : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ChatChannels_ChannelType_ReferenceId",
                table: "ChatChannels");

            migrationBuilder.AddColumn<string>(
                name: "IdempotencyKey",
                table: "Matches",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Seasons_IsActive",
                table: "Seasons",
                column: "IsActive",
                unique: true,
                filter: "\"IsActive\" = true");

            migrationBuilder.CreateIndex(
                name: "IX_Matches_IdempotencyKey",
                table: "Matches",
                column: "IdempotencyKey",
                unique: true,
                filter: "\"IdempotencyKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ChatChannels_ChannelType_ReferenceId",
                table: "ChatChannels",
                columns: new[] { "ChannelType", "ReferenceId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Seasons_IsActive",
                table: "Seasons");

            migrationBuilder.DropIndex(
                name: "IX_Matches_IdempotencyKey",
                table: "Matches");

            migrationBuilder.DropIndex(
                name: "IX_ChatChannels_ChannelType_ReferenceId",
                table: "ChatChannels");

            migrationBuilder.DropColumn(
                name: "IdempotencyKey",
                table: "Matches");

            migrationBuilder.CreateIndex(
                name: "IX_ChatChannels_ChannelType_ReferenceId",
                table: "ChatChannels",
                columns: new[] { "ChannelType", "ReferenceId" });
        }
    }
}
