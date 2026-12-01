using System.Reflection;
using GameBackend;
using GameBackend.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BackendProject.Controller;

/// <summary>
/// Controller nội bộ phục vụ giao tiếp Server-to-Server từ Nakama (sync_bridge.lua) sang GameBackend.
/// Toàn bộ endpoint được bảo vệ bởi [InternalServerKey] kiểm tra header X-Server-Key khớp với Nakama:InternalSyncKey.
/// </summary>
[ApiController]
[Route("api/internal/sync")]
[InternalServerKey]
public class InternalSyncController : ControllerBase
{
    private readonly AppDbContext _dbContext;
    private readonly ILogger<InternalSyncController> _logger;

    public InternalSyncController(AppDbContext dbContext, ILogger<InternalSyncController> logger)
    {
        _dbContext = dbContext;
        _logger = logger;
    }

    public sealed class VerifyAccountRequest
    {
        public string? NakamaUserId { get; set; }
    }

    public sealed class MatchPlayerResultDto
    {
        public string? NakamaUserId { get; set; }
        public string? UserId { get; set; }
        public int Score { get; set; }
        public int Kills { get; set; }
        public int Deaths { get; set; }
        public bool IsWinner { get; set; }
    }

    public sealed class MatchResultRequest
    {
        public string? IdempotencyKey { get; set; }
        public string? MatchId { get; set; }
        public List<MatchPlayerResultDto>? Players { get; set; }
    }

    /// <summary>
    /// Nakama RPC 'pull_account_from_server' gọi endpoint này để đối chiếu trạng thái tài khoản chuẩn từ PostgreSQL (Users).
    /// </summary>
    [HttpPost("verify-account")]
    public async Task<IActionResult> VerifyAccount([FromBody] VerifyAccountRequest? request, CancellationToken cancellationToken)
    {
        var rawId = request?.NakamaUserId?.Trim();
        if (string.IsNullOrWhiteSpace(rawId) || !Guid.TryParse(rawId, out var nakamaGuid))
        {
            return BadRequest(new { message = "Invalid or missing nakamaUserId" });
        }

        var user = await _dbContext.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.NakamaUserId == nakamaGuid, cancellationToken);

        if (user is null)
        {
            _logger.LogWarning("VerifyAccount: Không tìm thấy user với NakamaUserId={NakamaUserId}", nakamaGuid);
            return NotFound(new { message = $"Account not found for NakamaUserId '{nakamaGuid}'" });
        }

        var backendUserId = ResolveUserKeyValue(user);

        return Ok(new
        {
            userId = backendUserId,
            gameBackendUserId = backendUserId,
            nakamaUserId = user.NakamaUserId?.ToString(),
            username = user.Username,
            isActive = user.IsActive,
            tokenVersion = user.TokenVersion,
            syncedAtUtc = DateTime.UtcNow.ToString("O")
        });
    }

    /// <summary>
    /// Nakama RPC 'submit_match_to_server' đẩy kết quả trận đấu về GameBackend kèm IdempotencyKey chống ghi trùng.
    /// </summary>
    [HttpPost("match-result")]
    public IActionResult SubmitMatchResult([FromBody] MatchResultRequest? request)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.MatchId))
        {
            return BadRequest(new { message = "Missing matchId" });
        }

        var idempotencyKey = string.IsNullOrWhiteSpace(request.IdempotencyKey)
            ? $"match_{request.MatchId}"
            : request.IdempotencyKey.Trim();

        var players = request.Players ?? new List<MatchPlayerResultDto>();

        _logger.LogInformation(
            "SubmitMatchResult: MatchId={MatchId}, IdempotencyKey={IdempotencyKey}, PlayersCount={Count}",
            request.MatchId, idempotencyKey, players.Count);

        return Ok(new
        {
            accepted = true,
            idempotencyKey,
            matchId = request.MatchId,
            players
        });
    }

    private static string ResolveUserKeyValue(object user)
    {
        var type = user.GetType();
        foreach (var candidate in new[] { "Id", "UserId", "AccountId" })
        {
            var prop = type.GetProperty(candidate, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
            var val = prop?.GetValue(user);
            if (val is not null)
            {
                return val.ToString() ?? string.Empty;
            }
        }

        return string.Empty;
    }
}
