using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GameBackend.Migrations.Game
{
    /// <inheritdoc />
    public partial class AddUserForeignKeysAndOptimizeDb : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_Matches_WinnerUserId",
                table: "Matches",
                column: "WinnerUserId",
                filter: "\"WinnerUserId\" IS NOT NULL");

            // Chuẩn hóa QueueType về chữ thường để truy vấn Leaderboard tận dụng composite index (SeasonId, QueueType, Rating DESC)
            migrationBuilder.Sql(@"
                UPDATE ""PlayerRatings"" AS pr
                SET ""QueueType"" = LOWER(TRIM(pr.""QueueType""))
                WHERE pr.""QueueType"" <> LOWER(TRIM(pr.""QueueType""))
                  AND NOT EXISTS (
                      SELECT 1
                      FROM ""PlayerRatings"" AS existing
                      WHERE existing.""UserId"" = pr.""UserId""
                        AND existing.""SeasonId"" = pr.""SeasonId""
                        AND existing.""QueueType"" = LOWER(TRIM(pr.""QueueType""))
                  );
            ");

            // Bảo đảm toàn vẹn tham chiếu (Foreign Keys) giữa các bảng gameplay và bảng Users (AppDbContext)
            migrationBuilder.AddForeignKey(
                name: "FK_MatchParticipants_Users_UserId",
                table: "MatchParticipants",
                column: "UserId",
                principalTable: "Users",
                principalColumn: "UserId",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_PlayerRatings_Users_UserId",
                table: "PlayerRatings",
                column: "UserId",
                principalTable: "Users",
                principalColumn: "UserId",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_ChatMessages_Users_SenderUserId",
                table: "ChatMessages",
                column: "SenderUserId",
                principalTable: "Users",
                principalColumn: "UserId",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_Matches_Users_WinnerUserId",
                table: "Matches",
                column: "WinnerUserId",
                principalTable: "Users",
                principalColumn: "UserId",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Matches_Users_WinnerUserId",
                table: "Matches");

            migrationBuilder.DropForeignKey(
                name: "FK_ChatMessages_Users_SenderUserId",
                table: "ChatMessages");

            migrationBuilder.DropForeignKey(
                name: "FK_PlayerRatings_Users_UserId",
                table: "PlayerRatings");

            migrationBuilder.DropForeignKey(
                name: "FK_MatchParticipants_Users_UserId",
                table: "MatchParticipants");

            migrationBuilder.DropIndex(
                name: "IX_Matches_WinnerUserId",
                table: "Matches");
        }
    }
}
