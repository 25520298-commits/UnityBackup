using System.ComponentModel.DataAnnotations;
using GameBackend.Data;
using GameBackend.Models;
using GameBackend.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using GameMatch = GameBackend.Models.Match;

namespace GameBackend.Controllers
{
    /// <summary>
    /// Controller nội bộ phục vụ giao tiếp Server-to-Server từ Nakama (fps_match.lua / sync_bridge.lua) sang GameBackend.
    /// Toàn bộ endpoint được bảo vệ bởi [InternalServerKey] (header X-Server-Key).
    /// </summary>
    [ApiController]
    [Route("api/internal/sync")]
    [InternalServerKey]
    public class InternalSyncController : ControllerBase
    {
        private readonly AppDbContext _appDb;
        private readonly GameDbContext _gameDb;
        private readonly ILogger<InternalSyncController> _logger;

        public InternalSyncController(
            AppDbContext appDb,
            GameDbContext gameDb,
            ILogger<InternalSyncController> logger)
        {
            _appDb = appDb;
            _gameDb = gameDb;
            _logger = logger;
        }

        // ==================== 1. NAKAMA XÁC MINH TÀI KHOẢN & CẬP NHẬT IP ====================
        /// <summary>
        /// POST /api/internal/sync/verify-account — Nakama gọi để xác minh tài khoản theo NakamaUserId,
        /// cập nhật LastLoginIp/LastLoginAt và trả về trạng thái IsActive + TokenVersion mới nhất.
        /// </summary>
        [HttpPost("verify-account")]
        public async Task<IActionResult> VerifyAccount([FromBody] VerifyAccountSyncRequest request)
        {
            if (!Guid.TryParse(request.NakamaUserId, out var nakamaGuid))
                return BadRequest(new { message = "nakamaUserId không hợp lệ." });

            var user = await _appDb.Users
                .FirstOrDefaultAsync(u => u.NakamaUserId == nakamaGuid, HttpContext.RequestAborted);

            if (user == null)
            {
                _logger.LogWarning("Không tìm thấy User khớp NakamaUserId={NakamaUserId}", nakamaGuid);
                return NotFound(new { message = "Tài khoản chưa được liên kết với GameBackend." });
            }

            if (!string.IsNullOrWhiteSpace(request.ClientIp) && request.ClientIp != "unknown")
            {
                var trimmedIp = request.ClientIp.Trim();
                user.LastLoginIp = trimmedIp.Length > 45 ? trimmedIp[..45] : trimmedIp;
                user.LastLoginAt = DateTime.UtcNow;
                await _appDb.SaveChangesAsync(HttpContext.RequestAborted);
            }

            return Ok(new
            {
                userId = user.Id,
                username = user.Username,
                nakamaUserId = user.NakamaUserId?.ToString(),
                isActive = user.IsActive,
                tokenVersion = user.TokenVersion,
                lastLoginIp = user.LastLoginIp,
                syncedAtUtc = DateTime.UtcNow
            });
        }

        // ==================== 2. NAKAMA ĐẨY KẾT QUẢ TRẬN ĐẤU VÀO POSTGRESQL ====================
        /// <summary>
        /// POST /api/internal/sync/match-result — Nhận kết quả trận (1v1/2v2) từ fps_match.lua, chống ghi trùng bằng IdempotencyKey,
        /// tự khởi tạo Season 1 nếu chưa có, tính biến động MMR (+25/-18 kèm bonus K/D) và lưu atomic trong 1 transaction PostgreSQL.
        /// </summary>
        [HttpPost("match-result")]
        public async Task<IActionResult> SubmitMatchResult([FromBody] MatchResultSyncRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.MatchId))
                return BadRequest(new { message = "Thiếu matchId." });

            if (request.Players == null || request.Players.Count == 0)
                return BadRequest(new { message = "Danh sách players không được rỗng." });

            var normalizedMatchId = request.MatchId.Trim();
            if (normalizedMatchId.Length > 64)
                normalizedMatchId = normalizedMatchId[..64];

            var idempotencyKey = string.IsNullOrWhiteSpace(request.IdempotencyKey)
                ? $"match_{normalizedMatchId}"
                : request.IdempotencyKey.Trim();
            if (idempotencyKey.Length > 128)
                idempotencyKey = idempotencyKey[..128];

            // Chống ghi trùng nếu Nakama retry cùng ExternalMatchId hoặc IdempotencyKey
            var existingMatch = await _gameDb.Matches
                .AsNoTracking()
                .FirstOrDefaultAsync(m =>
                    m.ExternalMatchId == normalizedMatchId ||
                    m.IdempotencyKey == idempotencyKey,
                    HttpContext.RequestAborted);

            if (existingMatch != null)
            {
                return Ok(new
                {
                    accepted = true,
                    alreadyProcessed = true,
                    matchId = normalizedMatchId,
                    databaseMatchId = existingMatch.MatchId
                });
            }

            // Ép danh sách NakamaUserId (string) sang List<Guid> để khớp kiểu Guid? của User.NakamaUserId
            var nakamaGuids = request.Players
                .Select(p => Guid.TryParse(p.NakamaUserId, out var g) ? g : Guid.Empty)
                .Where(g => g != Guid.Empty)
                .Distinct()
                .ToList();

            var userMap = await _appDb.Users
                .AsNoTracking()
                .Where(u => u.NakamaUserId.HasValue && nakamaGuids.Contains(u.NakamaUserId.Value))
                .ToDictionaryAsync(u => u.NakamaUserId!.Value, u => u, HttpContext.RequestAborted);

            var queueType = string.IsNullOrWhiteSpace(request.GameMode)
                ? "ranked"
                : request.GameMode.Trim().ToLowerInvariant();
            if (queueType.Length > 32) queueType = queueType[..32];

            var mapName = string.IsNullOrWhiteSpace(request.MapName) ? "DefaultMap" : request.MapName.Trim();
            if (mapName.Length > 64) mapName = mapName[..64];

            var startedAtUtc = request.StartedAtUtc?.UtcDateTime ?? DateTime.UtcNow;
            var endedAtUtc = request.EndedAtUtc?.UtcDateTime ?? DateTime.UtcNow;
            if (endedAtUtc < startedAtUtc)
                endedAtUtc = startedAtUtc;

            // Bọc transaction trong CreateExecutionStrategy để tương thích với EnableRetryOnFailure của Npgsql
            var strategy = _gameDb.Database.CreateExecutionStrategy();
            return await strategy.ExecuteAsync<IActionResult>(async () =>
            {
                await using var tx = await _gameDb.Database.BeginTransactionAsync(HttpContext.RequestAborted);
                try
                {
                    var activeSeason = await _gameDb.Seasons
                        .FirstOrDefaultAsync(s => s.IsActive, HttpContext.RequestAborted);

                    if (activeSeason == null)
                    {
                        activeSeason = new Season
                        {
                            Name = "Season 1",
                            StartAt = DateTime.UtcNow,
                            IsActive = true
                        };
                        _gameDb.Seasons.Add(activeSeason);
                        try
                        {
                            await _gameDb.SaveChangesAsync(HttpContext.RequestAborted);
                        }
                        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
                        {
                            _gameDb.Entry(activeSeason).State = EntityState.Detached;
                            activeSeason = await _gameDb.Seasons
                                .FirstAsync(s => s.IsActive, HttpContext.RequestAborted);
                        }
                    }

                    var match = new GameMatch
                    {
                        ExternalMatchId = normalizedMatchId,
                        IdempotencyKey = idempotencyKey,
                        GameMode = queueType,
                        MapName = mapName,
                        StartedAt = startedAtUtc,
                        EndedAt = endedAtUtc,
                        Status = MatchStatuses.Completed
                    };
                    _gameDb.Matches.Add(match);

                    try
                    {
                        await _gameDb.SaveChangesAsync(HttpContext.RequestAborted);
                    }
                    catch (DbUpdateException ex) when (IsUniqueViolation(ex))
                    {
                        await tx.RollbackAsync(HttpContext.RequestAborted);
                        _gameDb.ChangeTracker.Clear();

                        var concurrentMatch = await _gameDb.Matches
                            .AsNoTracking()
                            .FirstOrDefaultAsync(m =>
                                m.ExternalMatchId == normalizedMatchId ||
                                m.IdempotencyKey == idempotencyKey,
                                HttpContext.RequestAborted);

                        if (concurrentMatch != null)
                        {
                            return Ok(new
                            {
                                accepted = true,
                                alreadyProcessed = true,
                                matchId = normalizedMatchId,
                                databaseMatchId = concurrentMatch.MatchId
                            });
                        }

                        throw;
                    }

                    var results = new List<object>();
                    string? winnerUserId = null;
                    var bestWinnerScore = int.MinValue;
                    var bestWinnerKills = int.MinValue;

                    foreach (var p in request.Players)
                    {
                        if (!Guid.TryParse(p.NakamaUserId, out var playerNakamaGuid) ||
                            !userMap.TryGetValue(playerNakamaGuid, out var backendUser))
                        {
                            _logger.LogWarning("Bỏ qua NakamaUserId={NakamaUserId} vì chưa tồn tại trong bảng Users.", p.NakamaUserId);
                            continue;
                        }

                        var backendUserId = backendUser.Id?.Trim();
                        if (string.IsNullOrWhiteSpace(backendUserId) || backendUserId.Length > 16)
                        {
                            _logger.LogWarning("User.Id={UserId} không hợp lệ.", backendUser.Id);
                            continue;
                        }

                        var kills = Math.Max(0, p.Kills);
                        var deaths = Math.Max(0, p.Deaths);
                        var assists = Math.Max(0, p.Assists);
                        var score = Math.Max(0, p.Score);

                        var team = string.IsNullOrWhiteSpace(p.Team) ? "Solo" : p.Team.Trim();
                        if (team.Length > 16) team = team[..16];

                        var rating = await _gameDb.PlayerRatings.FirstOrDefaultAsync(r =>
                            r.UserId == backendUserId &&
                            r.SeasonId == activeSeason.SeasonId &&
                            r.QueueType == queueType,
                            HttpContext.RequestAborted);

                        if (rating == null)
                        {
                            rating = new PlayerRating
                            {
                                UserId = backendUserId,
                                SeasonId = activeSeason.SeasonId,
                                QueueType = queueType,
                                Rating = 1000,
                                Wins = 0,
                                Losses = 0,
                                WinStreak = 0,
                                UpdatedAt = DateTime.UtcNow
                            };
                            _gameDb.PlayerRatings.Add(rating);
                        }

                        var before = rating.Rating;
                        var perfBonus = Math.Clamp(kills - deaths, -5, 10);
                        var delta = p.IsWinner
                            ? (25 + Math.Max(0, perfBonus))
                            : (-18 + Math.Max(0, perfBonus));

                        rating.Rating = Math.Max(0, before + delta);
                        var actualDelta = rating.Rating - before;

                        if (p.IsWinner)
                        {
                            rating.Wins += 1;
                            rating.WinStreak = rating.WinStreak >= 0 ? rating.WinStreak + 1 : 1;

                            if (kills > bestWinnerKills || (kills == bestWinnerKills && score > bestWinnerScore))
                            {
                                bestWinnerKills = kills;
                                bestWinnerScore = score;
                                winnerUserId = backendUserId;
                            }
                        }
                        else
                        {
                            rating.Losses += 1;
                            rating.WinStreak = rating.WinStreak <= 0 ? rating.WinStreak - 1 : -1;
                        }

                        rating.UpdatedAt = DateTime.UtcNow;

                        _gameDb.MatchParticipants.Add(new MatchParticipant
                        {
                            MatchId = match.MatchId,
                            UserId = backendUserId,
                            Team = team,
                            Kills = kills,
                            Deaths = deaths,
                            Assists = assists,
                            Score = score,
                            RatingDelta = actualDelta,
                            IsWinner = p.IsWinner,
                            JoinedAt = startedAtUtc,
                            LeftAt = endedAtUtc
                        });

                        results.Add(new
                        {
                            nakamaUserId = p.NakamaUserId,
                            userId = backendUser.Id,
                            team,
                            kills,
                            deaths,
                            assists,
                            score,
                            isWinner = p.IsWinner,
                            ratingBefore = before,
                            ratingAfter = rating.Rating,
                            ratingDelta = actualDelta,
                            mmrBefore = before,
                            mmrAfter = rating.Rating,
                            mmrDelta = actualDelta,
                            totalMatches = rating.Wins + rating.Losses,
                            wins = rating.Wins,
                            losses = rating.Losses,
                            winStreak = rating.WinStreak
                        });
                    }

                    if (results.Count == 0)
                    {
                        await tx.RollbackAsync(HttpContext.RequestAborted);
                        return UnprocessableEntity(new
                        {
                            message = "Không có người chơi hợp lệ đã liên kết tài khoản GameBackend để lưu trận."
                        });
                    }

                    match.WinnerUserId = winnerUserId;

                    await _gameDb.SaveChangesAsync(HttpContext.RequestAborted);
                    await tx.CommitAsync(HttpContext.RequestAborted);

                    _logger.LogInformation("Đã lưu trận {MatchId} (DbMatchId={DbId}) cho {Count} người chơi.",
                        normalizedMatchId, match.MatchId, results.Count);

                    return Ok(new
                    {
                        accepted = true,
                        alreadyProcessed = false,
                        matchId = normalizedMatchId,
                        databaseMatchId = match.MatchId,
                        winnerUserId,
                        players = results
                    });
                }
                catch (Exception ex)
                {
                    await tx.RollbackAsync(HttpContext.RequestAborted);
                    _logger.LogError(ex, "Lỗi khi lưu kết quả trận {MatchId} vào PostgreSQL.", normalizedMatchId);
                    return StatusCode(500, new { message = "Lỗi nội bộ khi lưu kết quả trận đấu." });
                }
            });
        }

        /// <summary>Kiểm tra ngoại lệ DbUpdateException có phải lỗi trùng khóa duy nhất PostgreSQL (SQLSTATE 23505) hay không.</summary>
        private static bool IsUniqueViolation(DbUpdateException ex)
        {
            return ex.InnerException is Npgsql.PostgresException { SqlState: "23505" };
        }
    }

    // ==================== DTOs GIAO TIẾP VỚI NAKAMA ====================
    public class VerifyAccountSyncRequest
    {
        [Required] public string NakamaUserId { get; set; } = string.Empty;
        public string? ClientIp { get; set; }
    }

    public class MatchResultSyncRequest
    {
        public string IdempotencyKey { get; set; } = string.Empty;
        [Required] public string MatchId { get; set; } = string.Empty;
        public string? GameMode { get; set; } = "Ranked";
        public string? MapName { get; set; } = "DefaultMap";
        public DateTimeOffset? StartedAtUtc { get; set; }
        public DateTimeOffset? EndedAtUtc { get; set; }
        public List<MatchPlayerResultItem> Players { get; set; } = new();
    }

    public class MatchPlayerResultItem
    {
        [Required] public string NakamaUserId { get; set; } = string.Empty;
        public string? Team { get; set; }
        public int Kills { get; set; }
        public int Deaths { get; set; }
        public int Assists { get; set; }
        public int Score { get; set; }
        public bool IsWinner { get; set; }
    }
}
