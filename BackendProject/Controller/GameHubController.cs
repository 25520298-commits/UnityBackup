using GameBackend.Data;
using GameBackend.Models;
using GameBackend.Security;
using GameBackend.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace GameBackend.Controllers;

/// <summary>
/// Controller quản lý dữ liệu trận đấu và Bảng xếp hạng (Leaderboard) theo từng mùa giải & chế độ (1v1, 2v2, deathmatch, TDM).
/// </summary>
[ApiController]
[Route("api/game")]
public class GameHubController : ControllerBase
{
    private readonly GameHubService _gameHub;
    private readonly GameDbContext _db;
    private readonly AppDbContext _appDb;

    public GameHubController(GameHubService gameHub, GameDbContext db, AppDbContext appDb)
    {
        _gameHub = gameHub;
        _db = db;
        _appDb = appDb;
    }

    public record CreateMatchRequest(
        string? ExternalMatchId,
        string GameMode,
        string MapName,
        List<string>? PlayerUserIds);

    public record CompleteMatchRequest(
        Guid MatchId,
        int SeasonId,
        string QueueType,
        string? WinnerUserId,
        List<ParticipantResultDto> Results);

    /// <summary>POST /api/game/matches (Internal Only) — Tạo bản ghi trận đấu mới và danh sách người tham gia ban đầu trong PostgreSQL.</summary>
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
            foreach (var rawUserId in request.PlayerUserIds
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Select(id => id.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var userId = rawUserId.Length > 16 ? rawUserId[..16] : rawUserId;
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

    /// <summary>POST /api/game/matches/complete (Internal Only) — Chốt kết quả trận và cập nhật điểm MMR/thắng-thua vào bảng xếp hạng.</summary>
    [InternalServerKey]
    [HttpPost("matches/complete")]
    public async Task<IActionResult> CompleteMatch([FromBody] CompleteMatchRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.QueueType))
            return BadRequest(new { message = "QueueType là bắt buộc." });

        var queueType = request.QueueType.Trim().ToLowerInvariant();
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

    /// <summary>
    /// GET /api/game/leaderboard — Trả về Top người chơi có điểm MMR cao nhất theo Season và QueueType (1v1/2v2),
    /// tận dụng composite index (SeasonId, QueueType, Rating DESC) và giới hạn LeaderboardPolicy (20 req/phút).
    /// </summary>
    [Authorize]
    [EnableRateLimiting("LeaderboardPolicy")]
    [HttpGet("leaderboard")]
    public async Task<IActionResult> GetLeaderboard(
        [FromQuery] int seasonId = 0,
        [FromQuery] string queueType = "1v1",
        [FromQuery] int limit = 50,
        CancellationToken ct = default)
    {
        var normalizedQueue = string.IsNullOrWhiteSpace(queueType)
            ? "1v1"
            : queueType.Trim().ToLowerInvariant();
        if (normalizedQueue.Length > 32)
            return BadRequest(new { message = "QueueType tối đa 32 ký tự." });
        var clampedLimit = Math.Clamp(limit, 1, 100);

        Season? season = seasonId > 0
            ? await _db.Seasons.AsNoTracking().FirstOrDefaultAsync(s => s.SeasonId == seasonId, ct)
            : await _db.Seasons.AsNoTracking().Where(s => s.IsActive).OrderByDescending(s => s.SeasonId).FirstOrDefaultAsync(ct)
              ?? await _db.Seasons.AsNoTracking().OrderByDescending(s => s.SeasonId).FirstOrDefaultAsync(ct);

        if (season == null)
        {
            return Ok(new
            {
                seasonId = 0,
                seasonName = "Season 1",
                queueType = normalizedQueue,
                entries = Array.Empty<object>()
            });
        }

        // So sánh trực tiếp QueueType đã chuẩn hóa chữ thường để PostgreSQL dùng composite index (SeasonId, QueueType, Rating DESC)
        var ratings = await _db.PlayerRatings
            .AsNoTracking()
            .Where(r => r.SeasonId == season.SeasonId && r.QueueType == normalizedQueue)
            .OrderByDescending(r => r.Rating)
            .ThenByDescending(r => r.Wins)
            .Take(clampedLimit)
            .ToListAsync(ct);

        var userIdKeys = ratings.Select(r => r.UserId).Distinct().ToList();
        var userMap = userIdKeys.Count > 0
            ? await _appDb.Users
                .AsNoTracking()
                .Where(u => userIdKeys.Contains(u.Id))
                .ToDictionaryAsync(u => u.Id, ct)
            : new Dictionary<string, User>();

        var entries = ratings
            .Select((r, index) =>
            {
                userMap.TryGetValue(r.UserId, out var user);
                return new
                {
                    rank = index + 1,
                    userId = r.UserId,
                    username = user?.Username ?? $"Player_{r.UserId}",
                    nakamaUserId = user?.NakamaUserId?.ToString() ?? string.Empty,
                    rating = r.Rating,
                    wins = r.Wins,
                    losses = r.Losses,
                    winStreak = r.WinStreak
                };
            })
            .ToList();

        return Ok(new
        {
            seasonId = season.SeasonId,
            seasonName = season.Name,
            queueType = normalizedQueue,
            entries
        });
    }
}
