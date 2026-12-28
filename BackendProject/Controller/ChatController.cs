using System.Security.Claims;
using GameBackend.Data;
using GameBackend.Models;
using GameBackend.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace GameBackend.Controllers;

/// <summary>
/// Controller quản lý kênh chat và lịch sử tin nhắn lưu trữ lâu dài (Global, Match, Team, Whisper)
/// có kiểm tra quyền truy cập kênh, tự động ẩn tin nhắn hết hạn (ExpiresAt) và giới hạn tốc độ ChatPolicy (30 req/phút).
/// </summary>
[Authorize]
[EnableRateLimiting("ChatPolicy")]
[ApiController]
[Route("api/chat")]
public class ChatController : ControllerBase
{
    private readonly GameHubService _gameHub;
    private readonly GameDbContext _db;

    public ChatController(GameHubService gameHub, GameDbContext db)
    {
        _gameHub = gameHub;
        _db = db;
    }

    private static readonly Dictionary<string, string> AllowedChannelTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Global"] = "Global",
        ["Match"] = "Match",
        ["Team"] = "Team",
        ["Whisper"] = "Whisper"
    };

    public record GetOrCreateChannelRequest(string ChannelType, string? ReferenceId);
    public record SendChatRequest(Guid ChannelId, string? SenderUserId, string Content);

    /// <summary>POST /api/chat/channels — Lấy hoặc tạo mới kênh chat (Global/Match/Team/Whisper) sau khi xác minh quyền truy cập.</summary>
    [HttpPost("channels")]
    public async Task<IActionResult> GetOrCreateChannel([FromBody] GetOrCreateChannelRequest request, CancellationToken ct)
    {
        if (!TryGetAuthenticatedUserId(out var authenticatedUserId))
            return Unauthorized(new { message = "Token không chứa UserId hợp lệ." });

        if (string.IsNullOrWhiteSpace(request.ChannelType))
            return BadRequest(new { message = "ChannelType là bắt buộc." });

        var rawType = request.ChannelType.Trim();
        if (!AllowedChannelTypes.TryGetValue(rawType, out var channelType))
            return BadRequest(new { message = "ChannelType chỉ chấp nhận: Global, Match, Team, Whisper." });

        var refId = string.IsNullOrWhiteSpace(request.ReferenceId) ? null : request.ReferenceId.Trim();
        if (channelType == "Global" && refId == null)
        {
            refId = "default";
        }
        else if (channelType == "Whisper")
        {
            if (!TryCanonicalizeWhisperRef(refId, out var canonicalRef))
                return BadRequest(new { message = "ReferenceId cho Whisper phải có dạng '{userId1}_{userId2}'." });

            refId = canonicalRef;
        }
        else if ((channelType == "Match" || channelType == "Team") && string.IsNullOrWhiteSpace(refId))
        {
            return BadRequest(new { message = $"ReferenceId là bắt buộc cho kênh {channelType}." });
        }

        if (channelType.Length > 20 || (refId?.Length > 64))
            return BadRequest(new { message = "ChannelType (<=20) hoặc ReferenceId (<=64) vượt quá độ dài cho phép." });

        var candidate = new ChatChannel
        {
            ChannelType = channelType,
            ReferenceId = refId,
            CreatedAt = DateTime.UtcNow
        };

        if (!await CanAccessChannelAsync(candidate, authenticatedUserId, ct))
            return Forbid();

        var existing = await _db.ChatChannels
            .FirstOrDefaultAsync(c => c.ChannelType == channelType && c.ReferenceId == refId, ct);

        if (existing != null)
            return Ok(existing);

        try
        {
            _db.ChatChannels.Add(candidate);
            await _db.SaveChangesAsync(ct);
            return Ok(candidate);
        }
        catch (DbUpdateException)
        {
            var concurrent = await _db.ChatChannels
                .FirstOrDefaultAsync(c => c.ChannelType == channelType && c.ReferenceId == refId, ct);
            if (concurrent != null)
                return Ok(concurrent);
            throw;
        }
    }

    /// <summary>GET /api/chat/channels/{channelId}/messages — Tải danh sách tin nhắn còn hạn (chưa xóa, ExpiresAt > Now) theo thứ tự thời gian.</summary>
    [HttpGet("channels/{channelId:guid}/messages")]
    public async Task<IActionResult> GetMessages(
        Guid channelId,
        [FromQuery] int limit = 50,
        CancellationToken ct = default)
    {
        if (!TryGetAuthenticatedUserId(out var authenticatedUserId))
            return Unauthorized(new { message = "Token không chứa UserId hợp lệ." });

        var channel = await _db.ChatChannels
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.ChannelId == channelId, ct);

        if (channel == null)
            return NotFound(new { message = "Không tìm thấy kênh chat." });

        if (!await CanAccessChannelAsync(channel, authenticatedUserId, ct))
            return Forbid();

        var now = DateTime.UtcNow;
        var messages = await _db.ChatMessages
            .AsNoTracking()
            .Where(m => m.ChannelId == channelId && !m.IsDeleted && m.ExpiresAt > now)
            .OrderByDescending(m => m.CreatedAt)
            .Take(Math.Clamp(limit, 1, 200))
            .OrderBy(m => m.CreatedAt)
            .ToListAsync(ct);

        return Ok(messages);
    }

    /// <summary>POST /api/chat/messages — Gửi tin nhắn mới vào kênh hợp lệ (chặn giả mạo SenderUserId khác JWT hiện tại).</summary>
    [HttpPost("messages")]
    public async Task<IActionResult> SendMessage([FromBody] SendChatRequest request, CancellationToken ct)
    {
        if (!TryGetAuthenticatedUserId(out var authenticatedUserId))
            return Unauthorized(new { message = "Token không chứa UserId hợp lệ." });

        if (!string.IsNullOrWhiteSpace(request.SenderUserId) &&
            !string.Equals(request.SenderUserId.Trim(), authenticatedUserId, StringComparison.OrdinalIgnoreCase))
            return Forbid();

        var channel = await _db.ChatChannels
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.ChannelId == request.ChannelId, ct);

        if (channel == null)
            return NotFound(new { message = "Không tìm thấy kênh chat." });

        if (!await CanAccessChannelAsync(channel, authenticatedUserId, ct))
            return Forbid();

        try
        {
            var created = await _gameHub.SendChatMessageAsync(
                request.ChannelId,
                authenticatedUserId,
                request.Content,
                ct);

            return Ok(created);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
    }

    /// <summary>Trích xuất và xác thực định dạng UserId từ claim NameIdentifier trong JWT đang đăng nhập.</summary>
    private bool TryGetAuthenticatedUserId(out string userId)
    {
        var userIdClaim = User.FindFirstValue(ClaimTypes.NameIdentifier)?.Trim();
        if (string.IsNullOrWhiteSpace(userIdClaim) || userIdClaim.Length > 16 || !IsValidUserIdFormat(userIdClaim))
        {
            userId = string.Empty;
            return false;
        }

        userId = userIdClaim;
        return true;
    }

    /// <summary>Kiểm tra chuỗi UserId chỉ chứa ký tự chữ/số và dài tối đa 16 ký tự.</summary>
    private static bool IsValidUserIdFormat(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 16)
            return false;

        foreach (var ch in value)
        {
            if (!char.IsLetterOrDigit(ch))
                return false;
        }

        return true;
    }

    /// <summary>Chuẩn hóa mã phòng chat riêng (Whisper) thành cặp '{idNhỏ}_{idLớn}' để hai người luôn vào chung một kênh duy nhất.</summary>
    private static bool TryCanonicalizeWhisperRef(string? rawRef, out string canonicalRef)
    {
        canonicalRef = string.Empty;
        if (string.IsNullOrWhiteSpace(rawRef))
            return false;

        var parts = rawRef.Split('_', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length != 2)
            return false;

        var idA = parts[0].ToLowerInvariant();
        var idB = parts[1].ToLowerInvariant();
        if (!IsValidUserIdFormat(idA) ||
            !IsValidUserIdFormat(idB) ||
            string.Equals(idA, idB, StringComparison.Ordinal))
        {
            return false;
        }

        canonicalRef = string.CompareOrdinal(idA, idB) < 0 ? $"{idA}_{idB}" : $"{idB}_{idA}";
        return true;
    }

    /// <summary>Kiểm tra quyền đọc/gửi tin nhắn trên kênh: Global mở chung, Whisper chỉ 2 chủ kênh, Match/Team chỉ người tham gia đúng trận/đội.</summary>
    private async Task<bool> CanAccessChannelAsync(ChatChannel channel, string userId, CancellationToken ct)
    {
        if (string.Equals(channel.ChannelType, "Global", StringComparison.OrdinalIgnoreCase))
            return true;

        if (string.Equals(channel.ChannelType, "Whisper", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(channel.ReferenceId))
                return false;

            var parts = channel.ReferenceId.Split('_', StringSplitOptions.RemoveEmptyEntries);
            return parts.Length == 2 &&
                   (string.Equals(userId, parts[0], StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(userId, parts[1], StringComparison.OrdinalIgnoreCase));
        }

        if (string.Equals(channel.ChannelType, "Match", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(channel.ChannelType, "Team", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(channel.ReferenceId))
                return false;

            var refParts = channel.ReferenceId.Split(':', 2, StringSplitOptions.TrimEntries);
            var matchRef = refParts[0];
            var teamFilter = (string.Equals(channel.ChannelType, "Team", StringComparison.OrdinalIgnoreCase) && refParts.Length == 2)
                ? refParts[1]
                : null;

            Guid? matchGuid = Guid.TryParse(matchRef, out var parsedGuid) ? parsedGuid : null;
            var matchId = await _db.Matches
                .AsNoTracking()
                .Where(m => (matchGuid.HasValue && m.MatchId == matchGuid.Value) || m.ExternalMatchId == matchRef)
                .Select(m => (Guid?)m.MatchId)
                .FirstOrDefaultAsync(ct);

            if (!matchId.HasValue)
                return false;

            var participantQuery = _db.MatchParticipants
                .AsNoTracking()
                .Where(p => p.MatchId == matchId.Value && p.UserId == userId);

            if (!string.IsNullOrWhiteSpace(teamFilter))
            {
                participantQuery = participantQuery.Where(p => p.Team == teamFilter);
            }

            return await participantQuery.AnyAsync(ct);
        }

        return false;
    }
}
