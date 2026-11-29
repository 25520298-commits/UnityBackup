using GameBackend.Data;
using GameBackend.Models;
using GameBackend.Services;
using Microsoft.AspNetCore.Mvc;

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

    [HttpPost("matches")]
    public async Task<IActionResult> CreateMatch([FromBody] CreateMatchRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.GameMode) || string.IsNullOrWhiteSpace(request.MapName))
            return BadRequest(new { message = "GameMode và MapName là bắt buộc." });

        var match = new GameBackend.Models.Match
        {
            ExternalMatchId = string.IsNullOrWhiteSpace(request.ExternalMatchId)
                ? null
                : request.ExternalMatchId.Trim(),
            GameMode = request.GameMode.Trim(),
            MapName = request.MapName.Trim(),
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

        _db.Matches.Add(match);
        await _db.SaveChangesAsync(ct);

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

    [HttpPost("matches/complete")]
    public async Task<IActionResult> CompleteMatch([FromBody] CompleteMatchRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.QueueType))
            return BadRequest(new { message = "QueueType là bắt buộc." });

        var updated = await _gameHub.CompleteMatchAndUpdateLeaderboardAsync(
            request.MatchId,
            request.SeasonId,
            request.QueueType.Trim(),
            request.WinnerUserId,
            request.Results,
            ct);

        if (!updated)
            return NotFound(new { message = "Không tìm thấy trận đấu với MatchId này." });

        return Ok(new { message = "Đã chốt trận và cập nhật bảng xếp hạng." });
    }

    [HttpGet("leaderboard")]
    public async Task<IActionResult> GetLeaderboard(
        [FromQuery] int seasonId,
        [FromQuery] string queueType = "Ranked",
        [FromQuery] int limit = 50,
        CancellationToken ct = default)
    {
        var rows = await _gameHub.GetTopLeaderboardAsync(seasonId, queueType, limit, ct);
        return Ok(rows);
    }
}