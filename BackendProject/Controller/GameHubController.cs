using GameBackend.Data;
using GameBackend.Models;
using GameBackend.Security;
using GameBackend.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GameBackend.Controllers;

[ApiController]
[Route("api/game")]
public class GameHubController : ControllerBase
{
    private readonly GameHubService _gameHub;
    private readonly GameDbContext _db;

    public GameHubController(GameHubService gameHub, GameDbContext db)
    {
        _gameHub = gameHub;
        _db = db;
    }

    public record CreateMatchRequest(
        string? ExternalMatchId,
        string GameMode,
        string MapName,
        List<int>? PlayerUserIds);

    public record CompleteMatchRequest(
        Guid MatchId,
        int SeasonId,
        string QueueType,
        int? WinnerUserId,
        List<ParticipantResultDto> Results);

    [InternalServerKey]
    [HttpPost("matches")]
    public async Task<IActionResult> CreateMatch([FromBody] CreateMatchRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.GameMode) || string.IsNullOrWhiteSpace(request.MapName))
            return BadRequest(new { message = "GameMode và MapName là bắt buộc." });

        var gameMode = request.GameMode.Trim();
        var mapName = request.MapName.Trim();
        var externalMatchId = string.IsNullOrWhiteSpace(request.ExternalMatchId)
            ? null
            : request.ExternalMatchId.Trim();

        if (gameMode.Length > 32 || mapName.Length > 64 || (externalMatchId?.Length > 64))
            return BadRequest(new { message = "GameMode (<=32), MapName (<=64), hoặc ExternalMatchId (<=64) vượt quá độ dài cho phép." });

        var match = new GameBackend.Models.Match
        {
            ExternalMatchId = externalMatchId,
            GameMode = gameMode,
            MapName = mapName,
            Status = MatchStatuses.InProgress,
            StartedAt = DateTime.UtcNow
        };

        if (request.PlayerUserIds is { Count: > 0 })
        {
            foreach (var userId in request.PlayerUserIds.Distinct())
            {
                match.Participants.Add(new GameBackend.Models.MatchParticipant
                {
                    UserId = userId,
                    Team = "Solo",
                    JoinedAt = DateTime.UtcNow
                });
            }
        }

        try
        {
            _db.Matches.Add(match);
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            return Conflict(new { message = "ExternalMatchId đã tồn tại." });
        }

        return Ok(new
        {
            match.MatchId,
            match.ExternalMatchId,
            match.GameMode,
            match.MapName,
            match.Status,
            match.StartedAt
        });
    }

    [InternalServerKey]
    [HttpPost("matches/complete")]
    public async Task<IActionResult> CompleteMatch([FromBody] CompleteMatchRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.QueueType))
            return BadRequest(new { message = "QueueType là bắt buộc." });

        var queueType = request.QueueType.Trim();
        if (queueType.Length > 32)
            return BadRequest(new { message = "QueueType tối đa 32 ký tự." });

        if (request.Results == null || request.Results.Count == 0)
            return BadRequest(new { message = "Results không được để trống." });

        try
        {
            var updated = await _gameHub.CompleteMatchAndUpdateLeaderboardAsync(
                request.MatchId,
                request.SeasonId,
                queueType,
                request.WinnerUserId,
                request.Results,
                ct);

            if (!updated)
                return NotFound(new { message = "Không tìm thấy trận đấu với MatchId này." });

            return Ok(new { message = "Đã chốt trận và cập nhật bảng xếp hạng." });
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
    }

    [Authorize]
    [HttpGet("leaderboard")]
    public async Task<IActionResult> GetLeaderboard(
        [FromQuery] int seasonId,
        [FromQuery] string queueType = "Ranked",
        [FromQuery] int limit = 50,
        CancellationToken ct = default)
    {
        var rows = await _gameHub.GetTopLeaderboardAsync(seasonId, queueType.Trim(), limit, ct);
        return Ok(rows);
    }
}
