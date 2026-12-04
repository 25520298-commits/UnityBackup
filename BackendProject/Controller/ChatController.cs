using System.Security.Claims;
using GameBackend.Data;
using GameBackend.Models;
using GameBackend.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GameBackend.Controllers;

[Authorize]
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
    public record SendChatRequest(Guid ChannelId, int SenderUserId, string Content);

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

        var messages = await _db.ChatMessages
            .AsNoTracking()
            .Where(m => m.ChannelId == channelId && !m.IsDeleted)
            .OrderByDescending(m => m.CreatedAt)
            .Take(Math.Clamp(limit, 1, 200))
            .OrderBy(m => m.CreatedAt)
            .ToListAsync(ct);

        return Ok(messages);
    }

    [HttpPost("messages")]
    public async Task<IActionResult> SendMessage([FromBody] SendChatRequest request, CancellationToken ct)
    {
        if (!TryGetAuthenticatedUserId(out var authenticatedUserId))
            return Unauthorized(new { message = "Token không chứa UserId hợp lệ." });

        if (request.SenderUserId > 0 && request.SenderUserId != authenticatedUserId)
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

    private bool TryGetAuthenticatedUserId(out int userId)
    {
        var userIdClaim = User.FindFirstValue(ClaimTypes.NameIdentifier);
        return int.TryParse(userIdClaim, out userId);
    }

    private static bool TryCanonicalizeWhisperRef(string? rawRef, out string canonicalRef)
    {
        canonicalRef = string.Empty;
        if (string.IsNullOrWhiteSpace(rawRef))
            return false;

        var parts = rawRef.Split('_', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length != 2 ||
            !int.TryParse(parts[0], out var idA) ||
            !int.TryParse(parts[1], out var idB) ||
            idA <= 0 || idB <= 0 || idA == idB)
        {
            return false;
        }

        canonicalRef = idA < idB ? $"{idA}_{idB}" : $"{idB}_{idA}";
        return true;
    }

    private async Task<bool> CanAccessChannelAsync(ChatChannel channel, int userId, CancellationToken ct)
    {
        if (string.Equals(channel.ChannelType, "Global", StringComparison.OrdinalIgnoreCase))
            return true;

        if (string.Equals(channel.ChannelType, "Whisper", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(channel.ReferenceId))
                return false;

            var parts = channel.ReferenceId.Split('_', StringSplitOptions.RemoveEmptyEntries);
            return parts.Length == 2 &&
                   int.TryParse(parts[0], out var idA) &&
                   int.TryParse(parts[1], out var idB) &&
                   (userId == idA || userId == idB);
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
